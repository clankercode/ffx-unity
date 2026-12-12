#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B254 (the owner, 2026-12-13: "loading from a save i made at a sphere just now put me back at the start of
    /// the level"). <c>--selftest-sphere-load --devsave=N --start-entrance=S</c> (a developer save made at a sphere; a
    /// fresh <c>--data-dir</c>): the developer save loads at its sphere, whose place and entrance are remembered. The
    /// party is then sent to entrance S of the same room, the far side of the area, so the entrance used to enter
    /// differs from the sphere's. It walks back to the sphere and saves there (Classic tab). The file must keep the
    /// sphere's entrance (the game's own rule: the sphere's script records it before the save menu opens). The party is
    /// sent to entrance S again, and the save is loaded from the Esc menu, then from the title. Each load must put the
    /// leader back at the sphere's entrance, near the sphere. Every distance is logged.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SphereLoadTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c, DownScan = 0xd0, StartScan = 0x30, TitleMap = 0x17, OpeningMap = 0x15d;
        private const double Limit = 600;
        private string _classic = "", _step = "start";
        private double _started;
        private bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-sphere-load")) new GameObject("Sphere load check").AddComponent<SphereLoadTest>();
        }

        private IEnumerator Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit --data-dir is required"); yield break; }
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=N (a developer save made at a sphere)"); yield break; }
            int start = GameSettings.Int("start-entrance", -1);
            if (start < 0) { Finish(false, "pass --start-entrance=S (another entrance of the sphere's room)"); yield break; }
            if (File.Exists(Path.Combine(_classic, "ffx_001"))) { Finish(false, "the data folder already holds saves: use a fresh one"); yield break; }

            while (!Late() && (GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance == null)) yield return null;
            if (_done) yield break;
            var host = GameHost.Instance!; var game = host.Game!; var ui = Ui.Instance!;
            host.Capture(this, true);
            game.SetFocus(true);

            // ---- 1. the developer save loads at its sphere: remember where ----
            _step = "settle at the sphere";
            yield return Settled(host, ui, 150);
            if (_done) yield break;
            var state = game.State;
            int map = state.Map, sphereEntrance = state.Entrance;
            if (sphereEntrance == start) { Finish(false, $"--start-entrance={start} is the sphere's own entrance"); yield break; }
            Vector3 sphere = Leader(host);
            Log($"map {map}: the developer save put the leader at entrance {sphereEntrance}, {Fmt(sphere)} (the sphere's side)");
            Shot("sphere-load-0-devsave");
            yield return EncountersOff(host);
            if (_done) yield break;

            // ---- 2. enter by the other entrance, walk back, save at the sphere ----
            yield return Enter(host, ui, game, map, start, sphere, "before the save");
            if (_done) yield break;
            _step = "talk to the sphere";
            // Ui.MenuUp counts a captured host as a menu, and click-to-move never walks under a menu: give the
            // input back for the walk, as a player's click would have it.
            host.Capture(this, false);
            yield return Walk(host, ui, sphere);
            host.Capture(this, true);
            if (_done) yield break;
            yield return Until(() => HasFirstChoice(host) || ui.OwnedSaveKind == 2, 10);
            if (_done) yield break;
            if (ui.OwnedSaveKind != 2) { yield return Wait(0.8); yield return Tap(game, ConfirmScan); }
            yield return Until(() => ui.OwnedSaveKind == 2, 10);
            if (_done) yield break;
            var page = ui.OwnedSaves;
            yield return Until(() => page.Listed, 5);
            if (_done) yield break;
            if (!page.ClassicBook)
            {
                page.Navigate(false, false, false, true, false); // Right: the Classic tab
                yield return Until(() => page.Listed && page.ClassicBook, 5);
                if (_done) yield break;
            }
            Log($"at the sphere the game's entrance is {game.State.Entrance} (entered by {start})");
            yield return Wait(0.5);
            _step = "a new Classic save at the sphere";
            page.Submit(); // row 0: "New save"
            string written = Path.Combine(_classic, "ffx_001");
            yield return Until(() => File.Exists(written) && ui.OwnedSaveKind == 0 && !ui.SaveBusy, 15);
            if (_done) yield break;
            yield return Wait(0.5);
            byte[] bytes = File.ReadAllBytes(written);
            if (!SaveLibrary.IsGood(bytes)) { Finish(false, "the sphere's save is not a good save"); yield break; }
            int fileEntrance = bytes[0xf8] | bytes[0xf9] << 8, fileMap = bytes[0xfa] | bytes[0xfb] << 8;
            Log($"the sphere's save ffx_001 loads at map {fileMap} entrance {fileEntrance} (the sphere's entrance is {sphereEntrance}, the room was entered by {start})");
            if (fileMap != map || fileEntrance != sphereEntrance)
            { Finish(false, $"the sphere's save loads at map {fileMap} entrance {fileEntrance}, not the sphere's {map}/{sphereEntrance}"); yield break; }

            // ---- 3. leave the sphere, load the save from the Esc menu ----
            yield return Enter(host, ui, game, map, start, sphere, "before the Esc-menu load");
            if (_done) yield break;
            _step = "Esc → Saves";
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 5);
            yield return Wait(0.6);
            Keys(ui, down: true); Keys(ui, confirm: true);
            yield return Until(() => ui.SavesPageOpen && page.Listed, 8);
            if (_done) yield break;
            _step = "pick Classic Save 1 on the Esc menu's Saves page";
            yield return Until(() => page.SelectForTest(true, true, "1"), 10);
            if (_done) yield break;
            page.Submit();
            if (!page.Confirming) { Finish(false, "the Esc menu's load asked for no confirmation"); yield break; }
            page.Accept();
            yield return Loaded(host, ui, game, map, sphereEntrance, sphere, "the Esc menu");
            if (_done) yield break;

            // ---- 4. leave again, go to the title, load it there ----
            yield return Enter(host, ui, game, map, start, sphere, "before the title load");
            if (_done) yield break;
            _step = "go to the title";
            if (!game.SavesTestHook(1)) { Finish(false, $"the title jump was not queued: {game.LastError}"); yield break; }
            // The opening (the campfire) ends on Start, held a quarter second as a player would (the title-reload check).
            double titleBy = Time.realtimeSinceStartupAsDouble + 120;
            while (!_done && !Late())
            {
                var s = host.View.Current;
                if (s != null && s.World.Map == TitleMap && game.LoadAvailability == 1 && ui.Messages.TitleChoices.Cursor >= 0) break;
                if (Time.realtimeSinceStartupAsDouble > titleBy)
                { Finish(false, $"stuck at '{_step}' for 120 s: map {s?.World.Map}, load {game.LoadAvailability}, cursor {ui.Messages.TitleChoices.Cursor}"); yield break; }
                if (s != null && s.World.Map == OpeningMap) { yield return Tap(game, StartScan); yield return Wait(0.5); }
                else yield return null;
            }
            if (_done) yield break;
            yield return Wait(1);
            _step = "the title's Load row";
            for (int i = 0; i < 6 && ui.Messages.TitleChoices.Cursor != 1; i++) { yield return Tap(game, DownScan); yield return Wait(0.5); }
            if (ui.Messages.TitleChoices.Cursor != 1) { Finish(false, "the title's cursor did not reach Load"); yield break; }
            yield return Tap(game, ConfirmScan);
            yield return Until(() => ui.OwnedSaveKind == 1 && page.Listed, 30);
            if (_done) yield break;
            yield return Wait(1);
            _step = "pick Classic Save 1 on the title's Load page";
            yield return Until(() => page.SelectForTest(true, true, "1"), 10);
            if (_done) yield break;
            page.Submit();
            if (!page.Confirming) { Finish(false, "the title's load asked for no confirmation"); yield break; }
            page.Accept();
            yield return Loaded(host, ui, game, map, sphereEntrance, sphere, "the title");
            if (_done) yield break;

            // ---- 5. quick saves (B254 review): they load where the party came in, never at a stale point ----
            // Right after a title load the game skips the map entry's autosave and has cleared +0xb8, so the
            // record reads entrance 0 of this map: a quick save here must still load at the entrance used.
            yield return QuickSave(host, ui, game, map, game.State.Entrance, "right after the title load");
            if (_done) yield break;
            yield return Enter(host, ui, game, map, start, sphere, "before a quick save away from the sphere");
            if (_done) yield break;
            Vector3 door = Leader(host);
            yield return QuickSave(host, ui, game, map, start, "away from the sphere after entering by another door");
            if (_done) yield break;
            yield return Enter(host, ui, game, map, sphereEntrance, sphere, "before the quick save's load");
            if (_done) yield break;
            _step = "Esc → Saves → the newest quick save";
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 5);
            yield return Wait(0.6);
            Keys(ui, down: true); Keys(ui, confirm: true);
            yield return Until(() => ui.SavesPageOpen && page.Listed, 8);
            if (_done) yield break;
            yield return Until(() => page.SelectForTest(false, false, ""), 10);
            if (_done) yield break;
            page.Submit();
            if (!page.Confirming) { Finish(false, "the quick save's load asked for no confirmation"); yield break; }
            page.Accept();
            yield return Loaded(host, ui, game, map, start, door, "the quick save");
            if (_done) yield break;
            Finish(true, $"map {map}: a sphere save made after entering by {start} loads at the sphere's entrance {sphereEntrance}, from the Esc menu and from the title; quick saves load at the entrance used");
        }

        /// <summary>Sends the party to <paramref name="entrance"/> of <paramref name="map"/> and logs how far that is from the sphere.</summary>
        private IEnumerator Enter(GameHost host, Ui ui, FfxGame game, int map, int entrance, Vector3 sphere, string why)
        {
            _step = $"enter map {map} by entrance {entrance} {why}";
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            string? refusal = game.MapJumpRefusal(map, entrance);
            while (refusal == FfxGame.MapJumpChecking && !Late()) { yield return null; refusal = game.MapJumpRefusal(map, entrance); }
            if (!string.IsNullOrEmpty(refusal)) { Finish(false, $"the jump to {map}/{entrance} was refused: {refusal}"); yield break; }
            string? level = host.View.Current?.World.Level;
            if (!game.RequestMapJump(map, entrance)) { Finish(false, $"the jump to {map}/{entrance} was not queued: {game.LastError}"); yield break; }
            yield return Until(() => host.View.Current is { } s && (s.World.MapChange || s.World.Level != level || game.State.Entrance == entrance), 15);
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            int now = game.State.Entrance;
            float far = Vector3.Distance(Leader(host), sphere);
            Log($"entered map {game.State.Map} by entrance {now} {why}: the leader is {far:F1} from the sphere");
            if (now != entrance) Finish(false, $"the jump to {map}/{entrance} arrived by entrance {now}");
        }

        /// <summary>Makes a quick save where the party stands and checks the file loads at map/<paramref name="entrance"/>.</summary>
        private IEnumerator QuickSave(GameHost host, Ui ui, FfxGame game, int map, int entrance, string why)
        {
            _step = $"a quick save {why}";
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            yield return Until(() => game.SaveAvailability == 1, 10);
            if (_done) yield break;
            long before = ui.SaveLibrary.Read().Find(e => !e.Stock)?.sequence ?? 0;
            ui.SaveHere(game);
            yield return Until(() => !ui.SaveBusy && (ui.SaveLibrary.Read().Find(e => !e.Stock)?.sequence ?? 0) > before, 15);
            if (_done) yield break;
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock)!;
            byte[] bytes = File.ReadAllBytes(entry.File);
            int fileEntrance = bytes[0xf8] | bytes[0xf9] << 8, fileMap = bytes[0xfa] | bytes[0xfb] << 8;
            Log($"quick save {entry.ShortName} {why} (entered by {game.State.Entrance}) loads at map {fileMap} entrance {fileEntrance}");
            if (fileMap != map || fileEntrance != entrance)
                Finish(false, $"the quick save {why} loads at map {fileMap} entrance {fileEntrance}, not {map}/{entrance}");
        }

        /// <summary>Waits for a load to finish and checks it put the leader back at the expected entrance and place.</summary>
        private IEnumerator Loaded(GameHost host, Ui ui, FfxGame game, int map, int sphereEntrance, Vector3 sphere, string from)
        {
            _step = $"the load from {from}";
            yield return Until(() => host.View.Current is { } s && s.World.Map == map && ui.OwnedSaveKind == 0 && !ui.SaveBusy, 90);
            if (_done) yield break;
            yield return Settled(host, ui, 90);
            if (_done) yield break;
            var state = game.State;
            Vector3 at = Leader(host);
            float near = Vector3.Distance(at, sphere);
            Log($"loaded from {from}: map {state.Map} entrance {state.Entrance}, the leader at {Fmt(at)}, {near:F1} from where it should stand");
            Shot($"sphere-load-{(from == "the title" ? "2-title" : from == "the quick save" ? "3-quick" : "1-esc")}");
            if (state.Map != map || state.Entrance != sphereEntrance)
                Finish(false, $"the load from {from} arrived at map {state.Map} entrance {state.Entrance}, not the sphere's {map}/{sphereEntrance}");
            else if (near > 6f)
                Finish(false, $"the load from {from} put the leader {near:F1} from where it should stand");
        }

        /// <summary>Walks to the talk target nearest the sphere's place and talks to it.</summary>
        private IEnumerator Walk(GameHost host, Ui ui, Vector3 sphere)
        {
            var ctrl = Field.ClickToMove.ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "no click-to-move controller"); yield break; }
            ctrl.WarmUpNow();
            yield return Until(() => { ctrl.WarmUpNow(); return ctrl.HasNav && ctrl.TalkTargetCount > 0; }, 15);
            if (_done) yield break;
            TalkTargetInfo target = default; float best = float.PositiveInfinity;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                float d = Vector3.Distance(RoomMap.MapData.World(t.PosX, t.PosY, t.PosZ), sphere);
                if (d < best) { best = d; target = t; }
            }
            for (int attempt = 1; attempt <= 3 && !_done; attempt++)
            {
                int confirms = ctrl.ConfirmsSent;
                if (!ctrl.StartWalkToTalkTarget(target)) { Finish(false, $"the walk to talk worker {target.WorkerId} did not start"); yield break; }
                Log($"walk {attempt} to talk worker {target.WorkerId} ({best:F1} from the sphere's place)");
                yield return Until(() => !ctrl.IsWalking, 150);
                if (_done) yield break;
                yield return Wait(1);
                if (ctrl.ConfirmsSent != confirms || HasFirstChoice(host) || ui.OwnedSaveKind == 2) yield break;
                Log($"walk {attempt} stopped ({ctrl.LastStopReason}), the leader {Vector3.Distance(Leader(host), sphere):F1} from the sphere");
                yield return Settled(host, ui, 60);
            }
            if (!_done && !HasFirstChoice(host) && ui.OwnedSaveKind != 2)
                Finish(false, $"three walks ended without talking to the sphere ({ctrl.LastStopReason})");
        }

        /// <summary>A random battle would end the walk: tap F3 (the encounter booster) until it reads none.</summary>
        private IEnumerator EncountersOff(GameHost host)
        {
            int before = host.View.Current.Boosters.Encounters;
            for (int tries = 0; tries < 6 && host.View.Current.Boosters.Encounters != 0; tries++)
            {
                host.TapUpdates(0x3d, 3);
                yield return Wait(0.6);
            }
            int now = host.View.Current.Boosters.Encounters;
            Log($"encounters {before} -> {now}");
            if (now != 0) Finish(false, $"the encounter booster stayed at {now}");
        }

        private IEnumerator Settled(GameHost host, Ui ui, double seconds)
        {
            double since = 0;
            yield return Until(() =>
            {
                if (host.View.Current is not { } s) return false;
                bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                    && StateView3D.Instance?.MapLevel == s.World.Level && !ui.SaveBusy && ui.OwnedSaveKind == 0 && !ui.Pause.Blocking;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!field) { since = 0; return false; }
                if (since == 0) since = now;
                return now - since > 3;
            }, seconds);
        }

        private IEnumerator Until(Func<bool> done, double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!_done && !done())
            {
                if (Late()) yield break;
                if (Time.realtimeSinceStartupAsDouble > end) { Finish(false, $"stuck at '{_step}' for {seconds:F0} s"); yield break; }
                yield return null;
            }
        }

        private static IEnumerator Wait(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static IEnumerator Tap(FfxGame game, int scan)
        {
            game.ScanInput(scan, true);
            yield return Wait(0.25);
            game.ScanInput(scan, false);
        }

        private static bool HasFirstChoice(GameHost host)
        {
            if (host.View.Current is not { } s) return false;
            foreach (var m in s.Messages)
                if (m.State != 0 && (m.Flags >> 8) > 0 && m.Choice == 0) return true;
            return false;
        }

        private static Vector3 Leader(GameHost host)
        {
            foreach (var a in host.View.Actors()) if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        private static string Fmt(Vector3 v) => $"({v.x:F1}, {v.y:F1}, {v.z:F1})";

        private static void Keys(Ui ui, bool down = false, bool confirm = false) =>
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = down, Confirm = confirm, AnyKey = true });

        private static void Shot(string name)
        {
            string directory = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(directory);
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, name + ".png"));
            Log($"picture {name}.png");
        }

        private bool Late()
        {
            if (_done) return true;
            if (Time.realtimeSinceStartupAsDouble - _started <= GameSettings.Int("selftest-timeout", (int)Limit)) return false;
            Finish(false, $"timed out at '{_step}'");
            return true;
        }

        private static void Log(string text) => Debug.Log($"ffx selftest: sphere load: {text}");

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            GameHost.Instance?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (sphere load: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
