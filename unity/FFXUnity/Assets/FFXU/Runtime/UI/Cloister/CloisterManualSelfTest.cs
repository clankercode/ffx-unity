// FFXU (lane B139, cloister-stuck): self-test for cloister manual choice, sphere interaction, and ordinary choice windows.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.RoomMap;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Cloister
{
    /// <summary>
    /// <c>--selftest-cloister-manual [--loadpack=PATH | --devsave=7] [--cloister-site=kilika|macalania|djose] --assume-focus --mute</c>.
    /// Verifies B139 (cloister-stuck):
    /// <list type="number">
    /// <item>With <c>--devsave=7</c> (not starting inside a cloister): interacts with the Besaid Beach save sphere
    /// (ordinary game choice window), moves the cursor with arrow keys, cancels via keyboard, then clicks the window
    /// and presses arrow keys before checking Esc, M, Start, zero hidden focusable UI controls, and zero text focus.</item>
    /// <item>Enters the cloister (directly from <c>--loadpack</c> or via <see cref="CloisterWarp"/>), waits for the
    /// Cloister of Trials offer, clicks the window, picks "Play it myself" via Down/Enter, presses LeftArrow, and
    /// checks Esc (PC menu open/close), M (room map open/close), zero hidden focusable controls, and zero text focus.</item>
    /// <item>Walks to a cloister sphere/pedestal, interacts via keyboard, navigates its choice prompt with arrow keys
    /// and Enter, presses LeftArrow, and checks Esc, M, Start (pause/unpause), zero hidden focusable controls, zero
    /// text focus, and zero Unity "Layout update is struggling" warnings.</item>
    /// </list>
    /// Fails promptly if game updates stall for 5 s while running.
    /// Installs in dev builds only (<see cref="BuildFlavor.IsDev"/>).
    /// </summary>
    [DefaultExecutionOrder(1120)]
    internal sealed class CloisterManualSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private const double StallSeconds = 5.0;
        /// <summary>
        /// The whole run's default deadline (<c>--selftest-timeout</c> overrides it). 180 s left no room (B306 review): boot,
        /// Besaid's choice window, the Kilika warp (its own steps have their limits and a 5 s stall check), the cloister's
        /// two checks and their menus took 170-200 s on x-boss and x-left while other players shared the box, and a run
        /// ended "timed out warping to Kilika" seconds short. A stall still fails in 5 s, so the extra room hides no hang.
        /// </summary>
        private const int DefaultTimeoutSeconds = 300;
        private static readonly int[] ArrowScans = { 0xc8, 0xd0, 0xcb, 0xcd }; // Up, Down, Left, Right

        private readonly SelfTestInput _input = new SelfTestInput("CloisterManualKB", "CloisterManualPad");
        private Mouse? _mouse;
        private readonly TalkTargetInfo[] _talkBuf = new TalkTargetInfo[96];
        private readonly bool[] _arrows = new bool[4];
        private CutsceneSkip.PlainMessageConfirmer _confirmer;
        private Action<int, int>? _tapConfirm;
        private bool _finished;
        private int _layoutWarnings;
        private string? _firstLayoutWarning;
        private string? _firstLayoutStack;
        private uint _lastUpdate;
        private double _lastUpdateAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Dev builds only, as the other self-tests are (B306): it warps the player between rooms and presses keys
            // into the game's menus.
            if (!BuildFlavor.IsDev || !GameSettings.Flag("selftest-cloister-manual")) return;
            new GameObject("Cloister manual self-test").AddComponent<CloisterManualSelfTest>();
        }

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition != null && condition.IndexOf("Layout update is struggling", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _layoutWarnings++;
                if (_firstLayoutWarning == null)
                {
                    _firstLayoutWarning = condition;
                    _firstLayoutStack = stackTrace;
                }
            }
        }

        private void Start()
        {
            _tapConfirm = (scan, updates) => GameHost.Instance?.TapUpdates(scan, updates);
            _lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            if (GameHost.Instance is { } host)
            {
                for (int i = 0; i < 4; i++) Hold(host, i, false);
                host.Capture(this, false);
            }
            if (_mouse != null)
            {
                if (_mouse.added) InputSystem.RemoveDevice(_mouse);
                _mouse = null;
            }
            _input.Dispose();
        }

        private void ResetStall(GameHost? host)
        {
            _lastUpdate = host?.View.Current?.Update ?? 0;
            _lastUpdateAt = Time.realtimeSinceStartupAsDouble;
        }

        private bool CheckStall(GameHost host, string where)
        {
            if (_finished) return true;
            if (host.Error.Length > 0) { Finish(false, $"{where}: host error: {host.Error}"); return true; }
            uint u = host.View.Current?.Update ?? 0;
            double now = Time.realtimeSinceStartupAsDouble;
            if (u != _lastUpdate)
            {
                _lastUpdate = u;
                _lastUpdateAt = now;
                return false;
            }
            if (now - _lastUpdateAt >= StallSeconds)
            {
                Finish(false, $"stalled at {where}: no game updates for {StallSeconds:F0} s (update={u})");
                return true;
            }
            return false;
        }

        private IEnumerator ClickScreen(Vector2 pos)
        {
            if (_mouse == null || !_mouse.added)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>("CloisterManualMouse");
            }
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = pos, buttons = 0 });
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = pos, buttons = 1 });
            yield return _input.WaitSeconds(0.05);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = pos, buttons = 0 });
            yield return _input.WaitSeconds(0.05);
        }

        private static int CountUnexpectedHiddenFocusables(string tag, out string summary)
        {
            var sb = new StringBuilder();
            int total = 0, unexpected = 0;
            foreach (var doc in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var root = doc.rootVisualElement;
                if (root == null) continue;
                root.Query<VisualElement>().ForEach(el =>
                {
                    if (!el.canGrabFocus) return;
                    total++;
                    bool visible = FfxuKeys.IsElementVisibleOnScreen(el);
                    if (!visible && !IsGuardedBugReportInput(el))
                    {
                        unexpected++;
                        sb.Append($"{doc.gameObject.name}:{el.GetType().Name}#{el.name}(disp={el.resolvedStyle.display},wb={el.worldBound}) ");
                    }
                });
            }
            summary = unexpected == 0 ? "NONE" : sb.ToString();
            Say($"[{tag}] focusable total={total}, unexpectedHidden={unexpected}: {summary}");
            return unexpected;
        }

        private static bool IsGuardedBugReportInput(VisualElement el)
        {
            for (var cur = el; cur != null; cur = cur.parent)
                if (cur.name == "pc-report-input") return true;
            return false;
        }

        // Each line carries the seconds since start-up, so a slow run shows which stage took its time.
        private static void Say(string msg) =>
            Debug.Log($"ffx selftest cloister-manual: [t={Time.realtimeSinceStartupAsDouble:F1}s] {msg}");

        private string DumpGates(GameHost host, Ui ui, string tag)
        {
            var s = host.View.Current;
            var k = Keyboard.current;
            var cl = ui.Cloister;
            var st = cl.State;
            var map = MapView.Instance;
            var doc = ui.GetComponent<UIDocument>();
            var focusedEl = doc?.rootVisualElement?.panel?.focusController?.focusedElement;
            string focusedDesc = focusedEl == null ? "null" : $"{focusedEl.GetType().Name}({(focusedEl as VisualElement)?.name ?? ""})";

            var sb = new StringBuilder();
            sb.Append($"[{tag}] ");
            sb.Append($"host=({host.InputState()}) ");
            sb.Append($"hotkeysFree={FfxuKeys.HotkeysFree(host)} textFocused={FfxuKeys.TextFieldFocused()} focusedEl={focusedDesc} ");
            sb.Append($"claimed={PcMenuRouting.Claimed} ");
            sb.Append($"blocked(Esc={FfxuKeys.IsKeyBlocked(k, Key.Escape)},M={FfxuKeys.IsKeyBlocked(k, Key.M)},Ent={FfxuKeys.IsKeyBlocked(k, Key.Enter)},Down={FfxuKeys.IsKeyBlocked(k, Key.DownArrow)}) ");
            if (s != null)
            {
                sb.Append($"world(map={s.World.Map},lvl={s.World.Level},ctrl={s.World.PlayerControl},paused={s.World.Paused},battle={s.World.Battle},chg={s.World.MapChange},load={s.World.SceneLoading},upd={s.Update}) ");
                sb.Append($"menus(mainMask=0x{s.Menus.MainMask:x},save={s.Menus.SaveState},esc={s.Menus.EscMenu},grid={s.SphereGrid.Open}) ");
                sb.Append($"msgs={s.Messages.Count}");
            }
            sb.Append($" pause(blocking={ui.Pause.Blocking},warm={ui.Pause.Warm},scr='{ui.Pause.Screen}') ");
            sb.Append($"cloister(offer={cl.OfferVisible},skip={cl.SkipActive},cur={cl.Cursor},room={st.Room},visit={st.Visit},unfin={st.Unfinished}) ");
            sb.Append($"map(active={MapView.Active},ready={map?.RoomReady},holds={map?.State.HoldsGame}) ");
            sb.Append($"layoutWarn={_layoutWarnings}");
            string line = sb.ToString();
            Say(line);
            return line;
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", DefaultTimeoutSeconds);
            bool Late() => _finished || Time.realtimeSinceStartupAsDouble > deadline;

            // 1. Wait for game start + field control + warm PC menu.
            while (!Late())
            {
                if (GameHost.Instance is { Error: { Length: > 0 } err }) { Finish(false, err); yield break; }
                if (GameHost.Instance is { Started: true, StartupPackPending: false, Game: { } g } h
                    && h.View.Current is { } s && Ui.Instance is { Pause: { Warm: true } }
                    && s.World.Map != PcMenuRouting.TitleMap && s.World.Map != OpeningView.ProjectLogoMap
                    && !s.World.MapChange && s.World.Level.StartsWith("/map/", StringComparison.Ordinal))
                {
                    if (s.World.PlayerControl) break;
                    if (!CutsceneSkip.HasChoice(s))
                    {
                        uint hidden = PickupToasts.Active ? g.PickupHidden(s.Update) : 0u;
                        _confirmer.Tick(s, hidden, _tapConfirm);
                    }
                }
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for field control"); yield break; }

            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            var cl = ui.Cloister;
            ResetStall(host);

            Say($"reached field map={host.View.Current!.World.Map} ({host.View.Current.World.Level})");
            DumpGates(host, ui, "field-ready");
            int hiddenAtBoot = CountUnexpectedHiddenFocusables("field-ready", out string bootHidden);
            if (hiddenAtBoot > 0)
            {
                Finish(false, $"hidden focusable controls present at field-ready ({hiddenAtBoot}): {bootHidden}");
                yield break;
            }

            bool ordinaryChoiceTested = false;

            // 2. If not starting inside an unfinished cloister, exercise an ordinary game choice window first
            //    (Besaid Beach save sphere on --devsave=7), then warp to the target cloister.
            if (!cl.State.Unfinished)
            {
                yield return RunOrdinaryChoiceCheck(host, game, ui, ok => ordinaryChoiceTested = ok);
                if (_finished) yield break;
                if (!ordinaryChoiceTested)
                {
                    Finish(false, "ordinary choice window check failed");
                    yield break;
                }

                string siteName = GameSettings.Arg("cloister-site") ?? "kilika";
                var site = CloisterSite.Find(siteName);
                if (site == null) { Finish(false, $"unknown --cloister-site={siteName}"); yield break; }
                Say($"warping to {site.Name} cloister (room {site.Room}) via CloisterWarp");
                IEnumerator warp = CloisterWarp.Run(site, CloisterWarp.Skip.None);
                while (warp.MoveNext())
                {
                    if (Late()) { Finish(false, $"timed out warping to {site.Name}"); yield break; }
                    yield return warp.Current;
                }
                if (!CloisterWarp.LastOk)
                {
                    Finish(false, $"cloister warp failed: {CloisterWarp.LastResult}");
                    yield break;
                }
                ResetStall(host);
            }

            // 3. Wait for Cloister offer to appear.
            double offerWait0 = Time.realtimeSinceStartupAsDouble;
            while (!Late() && !cl.OfferVisible)
            {
                if (CheckStall(host, "wait-offer")) yield break;
                if (Time.realtimeSinceStartupAsDouble - offerWait0 > 10.0)
                {
                    DumpGates(host, ui, "no-offer");
                    Finish(false, "cloister offer did not appear");
                    yield break;
                }
                yield return null;
            }
            if (Late()) yield break;
            DumpGates(host, ui, "offer-visible");

            // Click the window once (so UI Toolkit's DefaultEventSystem is active, as for a real player),
            // then choose "Play it myself" (row 2) with Down arrows + Enter.
            yield return ClickScreen(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
            yield return _input.WaitSeconds(0.1);
            for (int guard = 0; guard < 5 && cl.Cursor != 2 && cl.OfferVisible; guard++)
            {
                yield return _input.Tap(Key.DownArrow);
                yield return _input.WaitSeconds(0.08);
            }
            if (cl.Cursor != 2)
            {
                DumpGates(host, ui, "offer-cursor-wrong");
                Finish(false, $"expected cloister offer cursor 2, got {cl.Cursor}");
                yield break;
            }
            yield return _input.Tap(Key.Enter);
            yield return _input.WaitUntil(() => !cl.OfferVisible, StepLimit);
            if (cl.OfferVisible)
            {
                DumpGates(host, ui, "offer-did-not-close");
                Finish(false, "Enter did not dismiss cloister offer");
                yield break;
            }
            yield return _input.WaitSeconds(0.25);
            // Press LeftArrow and Tab in field: must NOT focus any hidden/off-screen UI Toolkit control
            // (including the pre-built off-screen pc-report-input guarded by FfxuKeys FocusInEvent/FocusEvent).
            yield return _input.Tap(Key.LeftArrow);
            yield return _input.WaitSeconds(0.1);
            yield return _input.Tap(Key.Tab);
            yield return _input.WaitSeconds(0.15);
            DumpGates(host, ui, "after-manual-and-left");

            if (!CheckFocusClean(host, ui, "after-manual")) yield break;
            bool escAfterManual = false;
            yield return CheckEscAndMap(host, ui, "after-manual", ok => escAfterManual = ok);
            if (_finished) yield break;
            if (!escAfterManual) { Finish(false, "Esc or M stuck right after manual cloister choice"); yield break; }

            // 4. Interact with a cloister sphere / pedestal and answer its game choice prompt with arrows + Enter.
            int talkCount = game.ReadTalkTargets(_talkBuf);
            var sNow = host.View.Current!;
            Vector3 playerPos = PlayerFieldPoint(sNow);
            Say($"cloister talk targets in room {sNow.World.Map}: count={talkCount}, player={playerPos:F1}");
            int bestIdx = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < talkCount; i++)
            {
                var t = _talkBuf[i];
                var pt = GameStateView.FieldPoint(new Vector3(t.PosX, t.PosY, t.PosZ));
                float d = Flat(pt - playerPos).magnitude;
                if (d < bestDist && d > 1f) { bestDist = d; bestIdx = i; }
            }
            if (bestIdx < 0)
            {
                Finish(false, $"no cloister talk targets found in room {sNow.World.Map}");
                yield break;
            }

            var target = _talkBuf[bestIdx];
            var goal = GameStateView.FieldPoint(new Vector3(target.PosX, target.PosY, target.PosZ));
            Say($"walking to cloister target worker={target.WorkerId} at {goal:F1} (dist={bestDist:F1})");
            bool sphereInteracted = false;
            yield return WalkAndInteractChoice(host, game, ui, goal, target.Reach, pickLastRow: false, ok => sphereInteracted = ok);
            if (_finished) yield break;
            if (!sphereInteracted)
            {
                Finish(false, "did not complete cloister sphere/pedestal choice interaction");
                yield break;
            }

            yield return _input.Tap(Key.LeftArrow);
            yield return _input.WaitSeconds(0.1);
            yield return _input.Tap(Key.Tab);
            yield return _input.WaitSeconds(0.15);
            DumpGates(host, ui, "after-sphere-and-left");

            if (!CheckFocusClean(host, ui, "after-sphere")) yield break;
            bool afterSphereOk = false;
            yield return CheckEscAndMap(host, ui, "after-sphere", ok => afterSphereOk = ok);
            if (_finished) yield break;
            if (!afterSphereOk) { Finish(false, "Esc or M stuck after cloister sphere interaction"); yield break; }

            // 5. Verify pad Start toggles pause and unpauses cleanly.
            bool startOk = false;
            yield return CheckPadStart(host, ui, "after-sphere", ok => startOk = ok);
            if (_finished) yield break;
            if (!startOk) { Finish(false, "Start pause toggle failed after cloister sphere interaction"); yield break; }

            if (_layoutWarnings > 0)
            {
                Say($"LAYOUT WARNINGS: count={_layoutWarnings}, first='{_firstLayoutWarning}'\n{_firstLayoutStack}");
                Finish(false, $"Unity emitted {_layoutWarnings} 'Layout update is struggling' warning(s): {_firstLayoutWarning}");
                yield break;
            }

            Finish(true, $"ordinaryChoice={ordinaryChoiceTested}, manual=True, sphere=True, start=True, hiddenFocus=0, layoutWarnings=0");
        }

        private IEnumerator RunOrdinaryChoiceCheck(GameHost host, FfxGame game, Ui ui, Action<bool> onDone)
        {
            var s0 = host.View.Current!;
            // Find the save sphere (f001) or nearest talkable target in the starting room (devsave 7 starts beside f001).
            Vector3 playerPos = PlayerFieldPoint(s0);
            Vector3 goal = Vector3.zero;
            float reach = 20f;
            bool found = false;

            foreach (var a in s0.Actors)
            {
                if (a.Model == "f001")
                {
                    goal = GameStateView.FieldPoint(a.Position);
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                int count = game.ReadTalkTargets(_talkBuf);
                float bestDist = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    var pt = GameStateView.FieldPoint(new Vector3(_talkBuf[i].PosX, _talkBuf[i].PosY, _talkBuf[i].PosZ));
                    float d = Flat(pt - playerPos).magnitude;
                    if (d < bestDist && d > 1f) { bestDist = d; goal = pt; reach = _talkBuf[i].Reach; found = true; }
                }
            }
            if (!found)
            {
                Say("ordinary-choice: no save sphere or talk target in starting room");
                onDone(false);
                yield break;
            }

            Say($"ordinary-choice: interacting with target at {goal:F1} (dist={Flat(goal - playerPos).magnitude:F1})");
            yield return ClickScreen(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
            yield return _input.WaitSeconds(0.1);

            bool choiceDone = false;
            yield return WalkAndInteractChoice(host, game, ui, goal, reach, pickLastRow: true, ok => choiceDone = ok);
            if (_finished || !choiceDone) { onDone(false); yield break; }

            yield return _input.Tap(Key.LeftArrow);
            yield return _input.WaitSeconds(0.1);
            yield return _input.Tap(Key.Tab);
            yield return _input.WaitSeconds(0.15);
            DumpGates(host, ui, "after-ordinary-choice");
            if (!CheckFocusClean(host, ui, "after-ordinary-choice")) { onDone(false); yield break; }

            bool escMapOk = false;
            yield return CheckEscAndMap(host, ui, "after-ordinary-choice", ok => escMapOk = ok);
            if (_finished || !escMapOk) { onDone(false); yield break; }

            bool startOk = false;
            yield return CheckPadStart(host, ui, "after-ordinary-choice", ok => startOk = ok);
            onDone(!_finished && startOk);
        }

        private bool CheckFocusClean(GameHost host, Ui ui, string tag)
        {
            int hidden = CountUnexpectedHiddenFocusables(tag, out string summary);
            if (hidden > 0)
            {
                Finish(false, $"{tag}: {hidden} hidden focusable control(s): {summary}");
                return false;
            }
            var focusedEl = ui.GetComponent<UIDocument>()?.rootVisualElement?.panel?.focusController?.focusedElement;
            if (focusedEl != null)
            {
                Finish(false, $"{tag}: unexpected UI Toolkit focus on {focusedEl.GetType().Name}({(focusedEl as VisualElement)?.name ?? ""})");
                return false;
            }
            if (FfxuKeys.TextFieldFocused())
            {
                Finish(false, $"{tag}: FfxuKeys.TextFieldFocused() stayed true");
                return false;
            }
            if (!FfxuKeys.HotkeysFree(host))
            {
                Finish(false, $"{tag}: FfxuKeys.HotkeysFree() is false ({host.InputState()})");
                return false;
            }
            return true;
        }

        private IEnumerator CheckEscAndMap(GameHost host, Ui ui, string phase, Action<bool> onDone)
        {
            bool escOpen = false, escClose = false, mapOpen = false, mapClose = false;

            yield return _input.Tap(Key.Escape);
            yield return _input.WaitUntil(() => ui.Pause.Blocking, 2.5);
            escOpen = ui.Pause.Blocking;
            Say($"{phase}: Esc open={escOpen}");
            if (escOpen)
            {
                yield return _input.WaitSeconds(0.2);
                yield return _input.Tap(Key.Escape);
                yield return _input.WaitUntil(() => !ui.Pause.Blocking, 2.5);
                escClose = !ui.Pause.Blocking;
                Say($"{phase}: Esc close={escClose}");
            }
            else
            {
                DumpGates(host, ui, $"{phase}-esc-failed");
            }
            yield return _input.WaitSeconds(0.2);
            ResetStall(host);

            var map = MapView.Instance;
            yield return _input.Tap(Key.M);
            yield return _input.WaitUntil(() => map != null && (map.State.HoldsGame || MapView.Active), 2.5);
            mapOpen = map != null && (map.State.HoldsGame || MapView.Active);
            Say($"{phase}: M open={mapOpen}");
            if (mapOpen)
            {
                yield return _input.WaitSeconds(0.35);
                yield return _input.Tap(Key.M);
                yield return _input.WaitUntil(() => map == null || (!map.State.HoldsGame && !MapView.Active), 2.5);
                mapClose = map == null || (!map.State.HoldsGame && !MapView.Active);
                Say($"{phase}: M close={mapClose}");
            }
            else
            {
                DumpGates(host, ui, $"{phase}-map-failed");
            }
            yield return _input.WaitSeconds(0.2);
            ResetStall(host);

            onDone(escOpen && escClose && mapOpen && mapClose);
        }

        private IEnumerator CheckPadStart(GameHost host, Ui ui, string phase, Action<bool> onDone)
        {
            // Match PauseView's own Start tap (ResumeFromCard holds the scan 0.22 s) and UiSelfTest's pause shot (>0.5 s
            // past Pause_Update fade-in).
            yield return _input.TapPad(GamepadButton.Start, 0.22);
            yield return _input.WaitUntil(() => host.View.Current is { World: { Paused: true } }, 2.5);
            bool paused = host.View.Current is { World: { Paused: true } };
            Say($"{phase}: Start pause={paused}");
            bool unpaused = false;
            if (paused)
            {
                yield return _input.WaitSeconds(0.7);
                for (int tries = 0; tries < 2 && !unpaused; tries++)
                {
                    yield return _input.TapPad(GamepadButton.Start, 0.22);
                    yield return _input.WaitUntil(() => host.View.Current is { World: { Paused: false } }, 2.0);
                    unpaused = host.View.Current is { World: { Paused: false } };
                }
                Say($"{phase}: Start unpause={unpaused}");
            }
            yield return _input.WaitSeconds(0.15);
            ResetStall(host);
            onDone(paused && unpaused);
        }

        private IEnumerator WalkAndInteractChoice(GameHost host, FfxGame game, Ui ui, Vector3 goal, float reach, bool pickLastRow, Action<bool> onDone)
        {
            ResetStall(host);
            var s0 = host.View.Current!;
            var data = MapData.Parse(game.ClassicMapGameData(s0.World.Level), s0.World.Map);
            Vector3 start = PlayerFieldPoint(s0);
            var way = data?.Walk != null ? MapRoute.Find(data.Walk, start, goal) : new List<Vector3> { goal };
            if (way.Count == 0) way.Add(goal);

            host.Capture(this, true);
            double started = Time.realtimeSinceStartupAsDouble;
            bool openedMsg = false;
            try
            {
                while (Time.realtimeSinceStartupAsDouble - started < 15.0)
                {
                    if (CheckStall(host, "walk-to-target")) { onDone(false); yield break; }
                    var s = host.View.Current!;
                    if (!s.World.PlayerControl || s.Messages.Count > 0)
                    {
                        openedMsg = true;
                        break;
                    }
                    Vector3 p = PlayerFieldPoint(s);
                    float dist = Flat(goal - p).magnitude;
                    if (dist <= Mathf.Max(reach * 0.85f, 18f))
                    {
                        Steer(host, goal - p, 1f);
                        yield return _input.WaitSeconds(0.12);
                        Steer(host, Vector3.zero, 1f);
                        SelfTestInput.TapIfIdle(host, 0x1c, 2);
                        yield return _input.WaitSeconds(0.35);
                        if (host.View.Current is { } s2 && (!s2.World.PlayerControl || s2.Messages.Count > 0))
                        {
                            openedMsg = true;
                            break;
                        }
                        continue;
                    }
                    int near = 0; float nearest = float.MaxValue;
                    for (int i = 0; i < way.Count; i++) { float d = Flat(way[i] - p).sqrMagnitude; if (d < nearest) { nearest = d; near = i; } }
                    int aim = Mathf.Min(near + 1, way.Count - 1);
                    while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 25f) aim++;
                    Steer(host, Flat(way[aim] - p), 1f);
                    yield return null;
                }
            }
            finally
            {
                for (int i = 0; i < 4; i++) Hold(host, i, false);
                host.Capture(this, false);
            }

            if (!openedMsg)
            {
                Say("walk-and-interact: failed to open prompt");
                onDone(false);
                yield break;
            }

            // Answer plain lines and choice windows using virtual keyboard arrows + Enter until control returns.
            ResetStall(host);
            double dlgStart = Time.realtimeSinceStartupAsDouble;
            bool sawChoice = false;
            int confirms = 0;
            while (Time.realtimeSinceStartupAsDouble - dlgStart < 15.0)
            {
                if (CheckStall(host, "choice-dialogue")) { onDone(false); yield break; }
                var s = host.View.Current!;
                bool anyMsg = false;
                for (int i = 0; i < s.Messages.Count; i++)
                    if (s.Messages[i].State != 0) { anyMsg = true; break; }
                if (!anyMsg && s.World.PlayerControl && confirms > 0)
                {
                    Say($"interaction finished after {confirms} confirm(s), sawChoice={sawChoice}");
                    break;
                }
                if (anyMsg)
                {
                    yield return _input.WaitSeconds(0.2);
                    if (CutsceneSkip.HasChoice(s))
                    {
                        sawChoice = true;
                        if (pickLastRow && ui.Messages?.Choices is { ShownRows: > 1 } list)
                        {
                            int last = list.ShownRows - 1;
                            for (int g = 0; g < 6 && ui.Messages?.Choices is { } cur && cur.Cursor != last; g++)
                            {
                                yield return _input.Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds);
                                yield return _input.WaitSeconds(0.15);
                            }
                            yield return _input.Tap(Key.UpArrow, SelfTestInput.GameHoldSeconds);
                            yield return _input.WaitSeconds(0.15);
                            yield return _input.Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds);
                            yield return _input.WaitSeconds(0.15);
                        }
                        else
                        {
                            yield return _input.Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds);
                            yield return _input.WaitSeconds(0.15);
                            yield return _input.Tap(Key.UpArrow, SelfTestInput.GameHoldSeconds);
                            yield return _input.WaitSeconds(0.15);
                        }
                    }
                    yield return _input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
                    confirms++;
                    yield return _input.WaitSeconds(0.35);
                    continue;
                }
                yield return null;
            }
            yield return _input.WaitSeconds(0.5);
            var endSnap = host.View.Current;
            bool done = sawChoice && endSnap != null && endSnap.World.PlayerControl;
            Say($"walk-and-interact result: done={done}, sawChoice={sawChoice}, ctrl={endSnap?.World.PlayerControl}");
            onDone(done);
        }

        private static Vector3 PlayerFieldPoint(Snapshot s)
        {
            foreach (var a in s.Actors)
                if (a.Player) return GameStateView.FieldPoint(a.Position);
            return s.Actors.Count > 0 ? GameStateView.FieldPoint(s.Actors[0].Position) : Vector3.zero;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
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
            Hold(host, 0, ahead > .38f);
            Hold(host, 1, ahead < -.38f);
            Hold(host, 2, across < -.38f);
            Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ArrowScans[arrow], down);
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            _input.Dispose();
            string at = $" (t={Time.realtimeSinceStartupAsDouble:F1}s)";
            if (pass) Debug.Log($"ffx selftest cloister-manual PASS: {detail}{at}");
            else Debug.LogError($"ffx selftest cloister-manual FAIL: {detail}{at}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
