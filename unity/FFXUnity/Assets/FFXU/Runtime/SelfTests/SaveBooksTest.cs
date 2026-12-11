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
    /// Lane B187 (the owner, 2026-12-10): every save kind after every load, and one order in the Anywhere tab.
    /// <c>--selftest-save-books --devsave=7</c> (Besaid, beside the save sphere; a fresh <c>--data-dir</c>):
    /// quick save → load it (the game is then in the Anywhere book) → talk to the sphere beside the start (Confirm,
    /// else walk to it) → save on the Classic tab
    /// (a Classic save after an Anywhere load) → save again on the Anywhere tab → Esc → Saves: the Anywhere tab lists
    /// newest first, the numbered save above the older quick save. Then the reverse: load the Classic save, talk to the
    /// sphere, save on the Anywhere tab. Finally, enter a battle, load the Anywhere quick save from inside the battle
    /// (load-anywhere), and save on the Classic tab at the sphere. Each step fails within its own limit and says where.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SaveBooksTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        private const double Limit = 400;
        private string _anywhere = "", _classic = "", _step = "start";
        private double _started;
        private bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-save-books")) new GameObject("Save books check").AddComponent<SaveBooksTest>();
        }

        private IEnumerator Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _anywhere = Path.Combine(Paths.Data, "anywhere");
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit --data-dir is required"); yield break; }
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=7 (Besaid, beside the save sphere)"); yield break; }
            if (Directory.Exists(_anywhere) || File.Exists(Path.Combine(_classic, "ffx_001")))
            { Finish(false, "the data folder already holds saves: use a fresh one"); yield break; }
            if (!UserSettings.Current.AnywhereSaves) { Finish(false, "Anywhere saves are off in this data folder"); yield break; }

            GameHost? host = null; FfxGame? game = null; Ui? ui = null;
            while (!Late() && (GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance == null)) yield return null;
            if (_done) yield break;
            host = GameHost.Instance!; game = host.Game!; ui = Ui.Instance!;
            host.Capture(this, true);
            game.SetFocus(true);

            // ---- 1. the field beside the sphere: remember where it is, quick save ----
            _step = "settle in the field";
            yield return Settled(host, ui, 150);
            if (_done) yield break;
            Vector3 sphereSide = Leader(host);
            _step = "quick save";
            ui.QuickSaveKey(game);
            if (!ui.SaveBusy) { Finish(false, $"the quick save did not start: {ui.SaveNotice}"); yield break; }
            yield return Until(() => !ui.SaveBusy, 10);
            var quick = ui.SaveLibrary.ReadManagedEntries();
            if (quick.Count != 1) { Finish(false, $"{quick.Count} quick saves, not 1"); yield break; }
            Log($"quick save {quick[0].ShortName} in the field; the game is in the {(game.AnywhereActive ? "Anywhere" : "Classic")} book");

            // ---- 2. load it: the game is in the Anywhere book ----
            _step = "load the quick save";
            yield return Wait(1.5); // the quick save's time and the next writes are apart by more than the clock's step
            if (!ui.LoadSave(quick[0])) { Finish(false, "the load did not start"); yield break; }
            yield return Until(() => !ui.SaveBusy, 60);
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            if (!game.AnywhereActive) { Finish(false, "an Anywhere load left the game in the Classic book"); yield break; }
            Log("loaded the quick save: the game is in the Anywhere book");

            // ---- 3. a Classic save at the sphere after the Anywhere load (the owner's report) ----
            yield return Wait(1.5);
            yield return SphereSave(host, game, ui, sphereSide, classic: true, "after an Anywhere load", "after-anywhere");
            if (_done) yield break;
            if (!game.AnywhereActive) { Finish(false, "a Classic save moved the session out of the Anywhere book"); yield break; }
            // ---- 4. the same sphere, the Anywhere tab ----
            yield return Wait(1.5);
            yield return SphereSave(host, game, ui, sphereSide, classic: false, "after an Anywhere load", "after-anywhere");
            if (_done) yield break;

            // ---- 5. Esc → Saves: the Anywhere tab newest first, kinds mixed ----
            _step = "the Saves page's order";
            yield return Settled(host, ui, 30);
            if (_done) yield break;
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 5);
            yield return Wait(0.6);
            Keys(ui, down: true); Keys(ui, confirm: true);
            var page = ui.OwnedSaves;
            yield return Until(() => ui.SavesPageOpen && page.Listed && !page.ClassicBook, 8);
            yield return Wait(0.8);
            if (_done) yield break;
            var rows = page.RowsForTest(ui.SaveLibrary.IndexSlotsNewestFirstTimed(false));
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                text.Append(i == 0 ? "" : ", ").Append(rows[i].Name).Append(" @").Append(new DateTime(rows[i].Ticks, DateTimeKind.Utc).ToString("HH:mm:ss.fff"));
                if (i > 0 && rows[i].Ticks > rows[i - 1].Ticks) { Finish(false, $"the Anywhere tab is not newest first: {text}"); yield break; }
            }
            Log($"the Anywhere tab: {text}");
            int save1 = rows.FindIndex(r => r.Name == "Save 1"), q1 = rows.FindIndex(r => r.Name == quick[0].ShortName);
            if (save1 < 0 || q1 < 0 || save1 > q1) { Finish(false, $"the sphere's Save 1 is not above the older {quick[0].ShortName}: {text}"); yield break; }
            Shot("save-books-anywhere-tab");
            yield return Wait(0.5);
            Keys(ui, back: true); Keys(ui, back: true);
            yield return Until(() => !ui.Pause.Blocking, 5);

            // ---- 6. the reverse: a Classic load, then an Anywhere save at the sphere ----
            _step = "load the Classic save";
            var classicSave = ui.SaveLibrary.ReadSlotPage(true, new[] { 1 }, 0, 1);
            if (classicSave.Count != 1) { Finish(false, "Classic Save 1 is not listed"); yield break; }
            yield return Settled(host, ui, 30);
            if (_done) yield break;
            if (!ui.LoadSave(classicSave[0])) { Finish(false, "the Classic load did not start"); yield break; }
            yield return Until(() => !ui.SaveBusy, 60);
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            if (game.AnywhereActive) { Finish(false, "a Classic load left the game in the Anywhere book"); yield break; }
            Log("loaded Classic Save 1: the game is in the Classic book");
            yield return Wait(1.5);
            yield return SphereSave(host, game, ui, sphereSide, classic: false, "after a Classic load", "after-classic");
            if (_done) yield break;
            if (game.AnywhereActive) { Finish(false, "an Anywhere save moved the session out of the Classic book"); yield break; }

            // ---- 7. load-anywhere from inside a battle, then a Classic save at the sphere ----
            _step = "enter a battle";
            yield return Settled(host, ui, 30);
            if (_done) yield break;
            if (!game.RequestBattle(8, 0, 4)) { Finish(false, $"the battle was not queued: {game.LastError}"); yield break; }
            yield return Until(() => host.View.Current is { } s && s.World.Battle
                && StateView3D.Instance?.MapLevel == s.World.Level && game.LoadAvailability == 3, 40);
            if (_done) yield break;
            yield return Wait(2);
            Log($"in battle (load availability {game.LoadAvailability}): loading {quick[0].ShortName}");
            _step = "load Anywhere quick save from battle";
            if (!ui.LoadSave(quick[0])) { Finish(false, "the load from battle did not start"); yield break; }
            yield return Until(() => !ui.SaveBusy && !LoadCover.Rule.Active, 60);
            yield return Settled(host, ui, 60);
            if (_done) yield break;
            if (!game.AnywhereActive) { Finish(false, "load-anywhere from battle left the game in the Classic book"); yield break; }
            Log($"loaded {quick[0].ShortName} from battle: the game is in the Anywhere book");
            yield return Wait(1.5);
            yield return SphereSave(host, game, ui, sphereSide, classic: true, "after a battle load", "after-battle-load");
            if (_done) yield break;
            if (!game.AnywhereActive) { Finish(false, "a Classic save after battle load moved the session out of the Anywhere book"); yield break; }
            Finish(true, "after an Anywhere load (field or battle) a sphere saved to both books; after a Classic load to the Anywhere book; the Anywhere tab lists newest first");
        }

        /// <summary>Walks to the sphere, opens its save screen, picks the book's tab and makes a new save there.</summary>
        private IEnumerator SphereSave(GameHost host, FfxGame game, Ui ui, Vector3 sphereSide, bool classic, string when, string shotTag)
        {
            string book = classic ? "Classic" : "Anywhere";
            _step = $"walk to the sphere for a {book} save {when}";
            string folder = classic ? _classic : _anywhere;
            string otherFolder = classic ? _anywhere : _classic;
            int before = Count(folder), otherBefore = Count(otherFolder);
            yield return Settled(host, ui, 30);
            if (_done) yield break;
            // every step starts beside the sphere (the developer save's place; a load puts the party back there):
            // Confirm talks to it, as the save self-test does. Walk to it only if that brought no choice.
            yield return Tap(game, ConfirmScan);
            double until = Time.realtimeSinceStartupAsDouble + 3;
            while (!_done && !HasFirstChoice(host) && ui.OwnedSaveKind != 2 && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (_done) yield break;
            if (!HasFirstChoice(host) && ui.OwnedSaveKind != 2)
            {
                yield return Walk(host, ui, sphereSide);
                if (_done) yield break;
            }

            _step = $"the sphere's choice ({book} save {when})";
            yield return Until(() => HasFirstChoice(host) || ui.OwnedSaveKind == 2, 10);
            if (_done) yield break;
            if (ui.OwnedSaveKind != 2) { yield return Wait(0.8); yield return Tap(game, ConfirmScan); }
            yield return Until(() => ui.OwnedSaveKind == 2, 10);
            if (_done) yield break;
            var page = ui.OwnedSaves;
            yield return Until(() => page.Listed, 5);
            if (_done) yield break;
            bool opened = page.ClassicBook;
            if (opened == game.AnywhereActive) { Finish(false, $"the save screen opened on the {(opened ? "Classic" : "Anywhere")} book, not the game's"); yield break; }
            if (opened != classic)
            {
                page.Navigate(false, false, !classic, classic, false); // Left: Anywhere, Right: Classic
                yield return Until(() => page.Listed && page.ClassicBook == classic, 5);
                if (_done) yield break;
            }
            yield return Wait(0.5);
            Shot($"save-books-{book.ToLowerInvariant()}-tab-{shotTag}");
            yield return Wait(0.3);
            _step = $"a new {book} save {when}";
            page.Submit(); // row 0: "New save"
            yield return Until(() => Count(folder) > before && ui.OwnedSaveKind == 0 && !ui.SaveBusy, 15);
            if (_done) yield break;
            if (Count(otherFolder) != otherBefore) { Finish(false, $"the {book} save also wrote to the other book"); yield break; }
            string written = Path.Combine(folder, $"ffx_{before + 1:D3}");
            if (!File.Exists(written) || !SaveLibrary.IsGood(File.ReadAllBytes(written)))
            { Finish(false, $"the {book} save is not a good save: {written}"); yield break; }
            if (classic && File.Exists(written + ".png"))
            { Finish(false, $"a Classic save wrote a thumbnail: {written}.png"); yield break; }
            Log($"{(classic ? "a" : "an")} {book} save at the sphere {when}: {Path.GetFileName(written)} ({ui.SaveNotice})");
        }

        /// <summary>Walks to the talk target nearest the starting place (the sphere) and talks to it.</summary>
        private IEnumerator Walk(GameHost host, Ui ui, Vector3 sphereSide)
        {
            var ctrl = Field.ClickToMove.ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "no click-to-move controller"); yield break; }
            ctrl.WarmUpNow();
            yield return Until(() => { ctrl.WarmUpNow(); return ctrl.HasNav && ctrl.TalkTargetCount > 0; }, 10);
            if (_done) yield break;
            TalkTargetInfo sphere = default; float best = float.PositiveInfinity;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                float d = Vector3.Distance(RoomMap.MapData.World(t.PosX, t.PosY, t.PosZ), sphereSide);
                if (d < best) { best = d; sphere = t; }
            }
            int confirms = ctrl.ConfirmsSent;
            if (!ctrl.StartWalkToTalkTarget(sphere)) { Finish(false, $"the walk to talk worker {sphere.WorkerId} did not start"); yield break; }
            Log($"Confirm brought no choice: walking to talk worker {sphere.WorkerId} ({best:F0} units from the starting place)");
            yield return Until(() => !ctrl.IsWalking, 40);
            if (_done) yield break;
            if (ctrl.ConfirmsSent == confirms && !HasFirstChoice(host) && ui.OwnedSaveKind != 2)
                Finish(false, $"the walk ended without talking to the sphere ({ctrl.LastStopReason})");
        }

        private static int Count(string folder)
        {
            int n = 0;
            for (int slot = 1; slot <= 199; slot++)
                if (File.Exists(Path.Combine(folder, $"ffx_{slot:D3}"))) n++;
            return n;
        }

        private IEnumerator Settled(GameHost host, Ui ui, double seconds)
        {
            double since = 0;
            yield return Until(() =>
            {
                if (host.View.Current is not { } s) return false;
                bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                    && StateView3D.Instance?.MapLevel == s.World.Level && !ui.SaveBusy && ui.OwnedSaveKind == 0;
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

        private static void Keys(Ui ui, bool down = false, bool confirm = false, bool back = false) =>
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = down, Confirm = confirm, Back = back, Escape = back, AnyKey = true });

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

        private static void Log(string text) => Debug.Log($"ffx selftest: save books: {text}");

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            GameHost.Instance?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (save books: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
