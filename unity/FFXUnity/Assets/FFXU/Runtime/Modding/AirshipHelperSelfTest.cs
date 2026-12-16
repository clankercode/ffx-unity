// FFXU (lane B355, airship-unlocks): live self-check for the bundled airship-helper mod on developer save 108.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B355 live check:
    /// <c>--selftest-airship-helper[=full|shot-only] --devsave=108 --mods --assume-focus
    /// [--airship-helper-shots=DIR] [--airship-helper-prefix=PREFIX]</c>.
    /// Boards the airship from <c>sins00</c> (map 322) via the Save Sphere, walks to Cid on <c>hiku08</c> (map 194)
    /// to open the NavMap (<c>hiku21</c>, map 382), verifies the bundled <c>airship-helper</c> window appears, and in
    /// <c>full</c> mode checks: cheat-mods-off refusal, unlock one (bit 2, Omega Ruins), unlock all (all 9 discoverable
    /// bits <c>0x07f5</c>), helper window visibility beside the airship password screen (with localized passwords),
    /// and flying to an unlocked destination (Omega Ruins, map 258).
    /// Lane B399: <c>--airship-helper-primers</c> also bundles <c>primer-helper</c> and checks its NavMap window: folded
    /// on arrival, beside the Airship Helper and clear of the game's list, folded and unfolded (pictures 01b and 01c).
    /// </summary>
    [DefaultExecutionOrder(210)]
    internal sealed class AirshipHelperSelfTest : MonoBehaviour
    {
        private const string ModId = "airship-helper";
        private const string PrimerModId = "primer-helper";
        private const int ConfirmScan = 0x1c;
        private const int FieldTalkScan = 0x2e; // C
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const double StallSeconds = 6.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private string _folder = "", _bundled = "", _shotsDir = "", _prefix = "airship-helper";
        private bool _shotOnly, _withPrimers, _done, _walking, _loggedActors, _navRoutineStarted, _clearedForTest;
        private double _started, _nextTap;
        private int _lastLoggedMap = -1, _stopIndex, _navStep;
        private readonly bool[] _arrows = new bool[4];
        private readonly List<Vector3> _stops = new List<Vector3>();
        private readonly SelfTestProgress _stall = new SelfTestProgress("AirshipHelper");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-airship-helper") && GameSettings.Arg("selftest-airship-helper") == null)
                return;
            var test = new GameObject("Airship helper check").AddComponent<AirshipHelperSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string mode = GameSettings.Arg("selftest-airship-helper");
            test._shotOnly = string.Equals(mode, "shot-only", StringComparison.OrdinalIgnoreCase);
            // B399: --airship-helper-primers also bundles primer-helper and checks its NavMap window
            test._withPrimers = GameSettings.Flag("airship-helper-primers");
            test._folder = Path.Combine(Paths.Data, "selftest-airship-helper-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-airship-helper-bundled");
            string shots = GameSettings.Arg("airship-helper-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "airship-helper-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            string prefix = GameSettings.Arg("airship-helper-prefix");
            if (!string.IsNullOrEmpty(prefix)) test._prefix = prefix;
            try { test.Prepare(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing bundled mod copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-airship-helper-stores");
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, _shotsDir, Path.Combine(Paths.Data, "selftest-airship-helper-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            // The copy is the bundled mod as shipped: it is on from the start (mod.toml `enabled = true`), so a data
            // folder with no saved choice for it exercises that default.
            CopyBundled(ModId);
            if (_withPrimers) CopyBundled(PrimerModId);
        }

        private void CopyBundled(string id)
        {
            string src = Path.Combine(Application.streamingAssetsPath, "mods", id);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string dst = Path.Combine(_bundled, id);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
        }

        private void Awake() => _started = Time.realtimeSinceStartupAsDouble;

        private void LateUpdate()
        {
            if (_done || _navRoutineStarted || GameHost.Instance is not { Started: true, Game: { } game } host) return;
            var s = host.View.Current;
            if (s == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > 180.0) { Finish(false, $"timed out on map {s.World.Map} ({s.World.Level})"); return; }

            if (_walking) return;

            if (s.World.Map != _lastLoggedMap)
            {
                _lastLoggedMap = s.World.Map;
                _loggedActors = false;
                _stops.Clear();
                _stopIndex = 0;
                _navStep = 0;
                Debug.Log($"ffx selftest airship-helper: entered map={s.World.Map} level={s.World.Level} story={s.World.Story} ctrl={s.World.PlayerControl}");
            }

            if (s.World.Map == 382)
            {
                ReleaseArrows(game);
                if (Math.Abs(game.Speed - 1.0) > 1e-6) game.SetSpeed(1.0);
                _navRoutineStarted = true;
                StartCoroutine(RunOnNavMap(host, game));
                return;
            }

            if (!_shotOnly && !_clearedForTest && s.World.Map != 0 && s.World.Map != 23 && s.World.Map != 348
                && s.World.PlayerControl && !s.World.MapChange)
            {
                if (game.AirshipDestinations() > 0)
                {
                    if (game.DevClearAirshipDestinations() > 0)
                    {
                        _clearedForTest = true;
                        Debug.Log("ffx selftest airship-helper: queued dev clear of discoverable destinations before entering hiku21");
                    }
                    return;
                }
                _clearedForTest = true;
            }
            if (!_shotOnly && _clearedForTest && game.AirshipDestinations() > 0) return;

            if (CheckStall(s, now)) return;
            DriveToNavMap(host, game, s, now);
        }

        private IEnumerator RunOnNavMap(GameHost host, FfxGame game)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 140.0;

            // Wait for NavMap layers, top help line, and the bundled airship-helper window to be visible
            byte[] mainW1 = null;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                var world = StateView3D.Instance;
                var modRt = ModRuntime.Instance;
                if (s != null && s.World.Map == 382 && world != null && world.MapLevel == s.World.Level
                    && !world.MapLayersForChecks.Pending(world.MapAssetLevel)
                    && world.LayerAnimations?.Loading != true
                    && modRt != null)
                {
                    mainW1 = WindowMessage(s, 1);
                    if (mainW1 != null) break;
                }
                yield return null;
            }
            if (mainW1 == null) { Finish(false, "NavMap or airship-helper window did not become ready"); yield break; }
            ulong mainW1Hash = BytesHash(mainW1);
            yield return new WaitForSecondsRealtime(0.7f);

            var rt = ModRuntime.Instance;
            // Lane B460: with every destination found on arrival, "Hide when all destinations are found" (on by default)
            // keeps the window shut; Esc › Mods opens it by hand. A save below nine shows it by itself, as before.
            if (rt != null && game.AirshipDestinations() == (int)FfxGame.AirshipDiscoverableMask)
            {
                yield return new WaitForSecondsRealtime(1.0f);
                if (rt.IsWindowShown(ModId, ModId))
                {
                    Finish(false, "airship-helper window showed itself on arrival with all 9 destinations found (hide_when_all_found is on)");
                    yield break;
                }
                Debug.Log("ffx selftest airship-helper: 9/9 on arrival: window stays shut; opening it from Esc › Mods");
                string err = rt.Host.RunAction(ModId, "toggle-window");
                if (err != null) { Finish(false, $"Esc › Mods toggle-window refused: {err}"); yield break; }
                double openBy = Time.realtimeSinceStartupAsDouble + 3.0;
                while (Time.realtimeSinceStartupAsDouble < openBy && !rt.IsWindowShown(ModId, ModId)) yield return null;
            }
            var win = rt?.Window(ModId, ModId);
            if (rt == null || win == null || !rt.IsWindowShown(ModId, ModId))
            {
                Finish(false, "airship-helper window missing on NavMap");
                yield break;
            }
            Debug.Log($"ffx selftest airship-helper: navmap ready screen={Screen.width}x{Screen.height} look={(Runtime.Looks.LiveLook.Classic ? "classic" : "remastered")} title='{rt.DrawnTitle(ModId, ModId)}' mask=0x{game.AirshipDestinations():x3}");
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-01-navmap-helper.png"));

            if (_withPrimers)
            {
                bool primersOk = false;
                yield return CheckPrimerWindow(rt, ok => primersOk = ok);
                if (!primersOk) yield break;
            }

            if (_shotOnly)
            {
                Finish(true, $"shot-only ok screen={Screen.width}x{Screen.height} look={(Runtime.Looks.LiveLook.Classic ? "classic" : "remastered")} title='{rt.DrawnTitle(ModId, ModId)}'");
                yield break;
            }

            // 1. Cheat mods OFF -> refusal toast, flags unchanged (and must start at 0x000 after dev clear)
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;
            yield return null;
            int maskBefore = game.AirshipDestinations();
            if (maskBefore != 0)
            {
                Finish(false, $"expected initial discoverable mask 0x000 after dev clear, got 0x{maskBefore:x3}");
                yield break;
            }
            int listIdx = FindItemIndex(win, ModItemKind.List);
            if (listIdx < 0) { Finish(false, "no destination list in helper window"); yield break; }
            rt.Host.Click(win, listIdx, 2); // select search_2 (Omega Ruins, bit 2)
            yield return null;
            int unlockOneIdx = FindButtonIndex(win, "Unlock:");
            if (unlockOneIdx < 0) { Finish(false, "no Unlock button in helper window"); yield break; }

            int toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, unlockOneIdx);
            yield return new WaitForSecondsRealtime(0.4f);
            int maskAfterRefusal = game.AirshipDestinations();
            if (maskAfterRefusal != maskBefore)
            {
                Finish(false, $"cheat-off refusal mutated flags: 0x{maskBefore:x3} -> 0x{maskAfterRefusal:x3}");
                yield break;
            }
            // The toast is the mod's name and the reason said short, and it shows whole on the screen's own pickup feed
            string refused = rt.Toasts.Count > 0 ? rt.Toasts[rt.Toasts.Count - 1] : "";
            string wantToast = ModHost.CheatRefusalToast("Airship Helper", ModHost.CheatsOff);
            if (rt.Toasts.Count != toastsBefore + 1 || refused != wantToast)
            {
                Finish(false, $"expected 1 refusal toast '{wantToast}', got delta={rt.Toasts.Count - toastsBefore} (last '{refused}')");
                yield break;
            }
            var pickups = Ui.Instance?.Pickups;
            int toastRow = -1;
            if (pickups != null) for (int i = 0; i < pickups.Count; i++) if (pickups.RowText(i) == refused) toastRow = i;
            float toastWidth = toastRow < 0 ? -1 : pickups.RowTextWidth(toastRow);
            Debug.Log($"ffx selftest airship-helper: cheat-off refused cleanly: '{refused}' ({toastWidth:0} px of {PickupFeed.TextMaxWidth:0} on screen)");
            if (toastWidth < 0 || toastWidth > PickupFeed.TextMaxWidth)
            {
                Finish(false, $"the refusal toast '{refused}' does not show whole: {toastWidth:0} px, a pickup feed row shows {PickupFeed.TextMaxWidth:0}");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-02-refused.png"));

            // 2. Cheat mods ON -> Unlock ONE (search_2, bit 2)
            UserSettings.Current.AllowCheatMods = true;
            yield return null;
            toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, unlockOneIdx);
            double waitUntil = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil
                && ((game.AirshipDestinations() & (1 << 2)) == 0 || rt.Toasts.Count <= toastsBefore))
                yield return null;
            if ((game.AirshipDestinations() & (1 << 2)) == 0 || rt.Toasts.Count != toastsBefore + 1)
            {
                Finish(false, $"unlock-one failed: mask=0x{game.AirshipDestinations():x3}, toastDelta={rt.Toasts.Count - toastsBefore}");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.45f);
            Debug.Log($"ffx selftest airship-helper: unlocked one: mask=0x{game.AirshipDestinations():x3} toast='{rt.Toasts[rt.Toasts.Count - 1]}'");
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-03-unlocked-one.png"));

            // 3. Unlock ALL (all 9 discoverable bits = 0x07f5)
            int unlockAllIdx = FindButtonIndex(win, "Unlock all");
            if (unlockAllIdx < 0) { Finish(false, "no Unlock all button in helper window"); yield break; }
            toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, unlockAllIdx);
            waitUntil = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil
                && (game.AirshipDestinations() != (int)FfxGame.AirshipDiscoverableMask || rt.Toasts.Count <= toastsBefore))
                yield return null;
            if (game.AirshipDestinations() != (int)FfxGame.AirshipDiscoverableMask || rt.Toasts.Count != toastsBefore + 1)
            {
                Finish(false, $"unlock-all failed: mask=0x{game.AirshipDestinations():x3}, toastDelta={rt.Toasts.Count - toastsBefore}");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.45f);
            waitUntil = Time.realtimeSinceStartupAsDouble + 3.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && !win.Collapsed) yield return null;
            string folded = rt.DrawnTitle(ModId, ModId) ?? "";
            Debug.Log($"ffx selftest airship-helper: unlocked all: mask=0x{game.AirshipDestinations():x3} collapsed={win.Collapsed} title='{folded}' toast='{rt.Toasts[rt.Toasts.Count - 1]}'");
            if (!win.Collapsed || rt.DrawnFold(ModId, ModId) != false || !folded.Contains("(9/9)", StringComparison.Ordinal))
            {
                Finish(false, $"helper did not fold at 9/9 (collapsed={win.Collapsed} title='{folded}')");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-04-unlocked-all.png"));

            // 4. Open airship Password screen -> verify helper window stays shown beside it & toggle Show passwords
            for (int tries = 0; tries < 4; tries++)
            {
                yield return TapKey(host, DownScan, 0.45f);
                var w1 = WindowMessage(host.View.Current, 1);
                if (w1 != null && BytesHash(w1) != mainW1Hash) break;
            }
            yield return TapKey(host, ConfirmScan, 0.55f); // opens Al Bhed riddles box (Window 0)
            waitUntil = Time.realtimeSinceStartupAsDouble + 8.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && Ui.Instance?.NameEntry?.Open != true)
            {
                if (WindowMessage(host.View.Current, 0) != null)
                    yield return TapKey(host, ConfirmScan, 0.5f);
                else
                    yield return null;
            }
            if (Ui.Instance?.NameEntry?.Open != true)
            {
                Finish(false, "password screen (NameEntry) did not open");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.35f);
            if (!rt.IsWindowShown(ModId, ModId))
            {
                Finish(false, "airship-helper window hid when airship password screen opened");
                yield break;
            }
            int showPwIdx = FindButtonIndex(win, "Show passwords");
            if (showPwIdx < 0)
            {
                Finish(false, "no Show passwords button on airship password screen helper");
                yield break;
            }
            if (!rt.ScreenPoint(win, showPwIdx, 0, out var pwBtnAt))
            {
                Finish(false, "Show passwords button has no screen bounds on airship password screen");
                yield break;
            }
            string picked = rt.PickedAt(pwBtnAt);
            if (!picked.Contains("mod-windows-password", StringComparison.Ordinal) || !picked.Contains("Button", StringComparison.Ordinal))
            {
                Finish(false, $"password helper button blocked by another layer: picked '{picked}'");
                yield break;
            }
            Debug.Log($"ffx selftest airship-helper: password helper hit-test ok: '{picked}'");
            rt.Host.Click(win, showPwIdx);
            yield return new WaitForSecondsRealtime(0.4f);
            Debug.Log($"ffx selftest airship-helper: password screen open, helper shown='{rt.DrawnTitle(ModId, ModId)}'");
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-05-password-screen.png"));

            // Submit blank password to return cleanly to the top menu
            Ui.Instance.NameEntry.SubmitForTest();
            yield return new WaitForSecondsRealtime(0.75f);
            // Dismiss "Password decipher failed!" (Window 2)
            for (int tries = 0; tries < 5; tries++)
            {
                if (WindowMessage(host.View.Current, 2) != null)
                {
                    yield return TapKey(host, ConfirmScan, 0.5f);
                    break;
                }
                yield return new WaitForSecondsRealtime(0.2f);
            }
            yield return new WaitForSecondsRealtime(0.5f);

            // 5. Return cursor to List (top option, matching mainW1Hash) and open Destination List
            for (int tries = 0; tries < 4; tries++)
            {
                var w1 = WindowMessage(host.View.Current, 1);
                if (w1 != null && BytesHash(w1) == mainW1Hash) break;
                yield return TapKey(host, UpScan, 0.35f);
            }
            yield return TapKey(host, ConfirmScan, 0.7f);
            waitUntil = Time.realtimeSinceStartupAsDouble + 8.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil)
            {
                var cur = host.View.Current;
                if (cur != null && (IsLayerShown(cur, 10) || IsLayerShown(cur, 11))) break;
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.4f);

            // Scroll to the bottom of the destination list (Down clamps at the last entry: Omega Ruins, map 258,
            // which was locked at maskBefore=0x000 before our cheat unlocked it).
            for (int step = 0; step < 28; step++)
                yield return TapKey(host, DownScan, 0.18f);
            yield return new WaitForSecondsRealtime(0.45f);
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-06-list-unlocked.png"));

            // 6. Fly to the highlighted newly unlocked destination
            yield return TapKey(host, ConfirmScan, 0.55f); // Confirm destination
            yield return TapKey(host, ConfirmScan, 0.55f); // Confirm travel

            waitUntil = Time.realtimeSinceStartupAsDouble + 25.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil)
            {
                var cur = host.View.Current;
                if (cur != null && cur.World.Map != 382 && cur.World.Map != 0 && cur.World.PlayerControl
                    && !cur.World.MapChange && !cur.World.SceneLoading
                    && StateView3D.Instance?.MapLevel == cur.World.Level)
                    break;
                yield return null;
            }
            UserSettings.Current.AllowCheatMods = savedAllow;
            var landed = host.View.Current;
            if (landed == null || !IsNewlyUnlockedDiscoverable(landed.World.Map, maskBefore))
            {
                Finish(false, $"did not land on a newly unlocked discoverable destination (maskBefore=0x{maskBefore:x3}); current map={landed?.World.Map} ({landed?.World.Level})");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.7f);
            if (rt.IsWindowShown(ModId, ModId))
            {
                Finish(false, $"airship-helper window stayed open after landing on map {landed.World.Map}");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-07-flew-unlocked.png"));

            // 7. Save after unlock, clear live flags to 0x000, reload the save, verify 0x7f5 returns and plays cleanly
            int landedMap = landed.World.Map;
            string landedLevel = landed.World.Level;
            var ui = Ui.Instance;
            if (ui == null) { Finish(false, "Ui.Instance missing before save+reload check"); yield break; }
            waitUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && game.SaveAvailability != 1) yield return null;
            if (game.SaveAvailability != 1) { Finish(false, $"save unavailable after landing on map {landedMap}"); yield break; }
            long seqBefore = ui.SaveLibrary.Read().Find(e => !e.Stock)?.sequence ?? 0;
            ui.SaveHere(game);
            waitUntil = Time.realtimeSinceStartupAsDouble + 15.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil
                && (ui.SaveBusy || (ui.SaveLibrary.Read().Find(e => !e.Stock)?.sequence ?? 0) <= seqBefore))
                yield return null;
            long seqAfter = ui.SaveLibrary.Read().Find(e => !e.Stock)?.sequence ?? 0;
            if (ui.SaveBusy || seqAfter <= seqBefore)
            {
                Finish(false, $"quick save after unlock did not finish (busy={ui.SaveBusy}, seq={seqBefore}->{seqAfter})");
                yield break;
            }
            if (game.DevClearAirshipDestinations() <= 0)
            {
                Finish(false, "failed to queue dev clear before reload check");
                yield break;
            }
            waitUntil = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && game.AirshipDestinations() != 0) yield return null;
            if (game.AirshipDestinations() != 0)
            {
                Finish(false, $"expected 0x000 before reload, got 0x{game.AirshipDestinations():x3}");
                yield break;
            }
            ui.Pause.Open(host, game, false);
            waitUntil = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && !ui.Pause.Blocking) yield return null;
            if (!ui.Pause.Blocking || ui.Pause.SavesPage == null || !ui.Pause.SavesPage(true))
            {
                Finish(false, "could not open Esc > Saves page to reload unlocked save");
                yield break;
            }
            var page = ui.OwnedSaves;
            waitUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil && (!ui.SavesPageOpen || !page.Listed || !page.SelectForTest(false, false, "")))
                yield return null;
            if (!ui.SavesPageOpen || !page.Listed)
            {
                Finish(false, "Saves page did not list the quick save after unlock");
                yield break;
            }
            page.Submit();
            if (!page.Confirming)
            {
                Finish(false, "reloading unlocked quick save did not prompt for confirmation");
                yield break;
            }
            page.Accept();
            waitUntil = Time.realtimeSinceStartupAsDouble + 45.0;
            while (Time.realtimeSinceStartupAsDouble < waitUntil)
            {
                var cur = host.View.Current;
                if (cur != null && !ui.SaveBusy && ui.OwnedSaveKind == 0 && !ui.Pause.Blocking
                    && cur.World.Map == landedMap && cur.World.PlayerControl && !cur.World.MapChange && !cur.World.SceneLoading
                    && game.AirshipDestinations() == (int)FfxGame.AirshipDiscoverableMask)
                    break;
                yield return null;
            }
            int reloadedMask = game.AirshipDestinations();
            var reloadedSnap = host.View.Current;
            if (reloadedMask != (int)FfxGame.AirshipDiscoverableMask || reloadedSnap == null
                || reloadedSnap.World.Map != landedMap || !reloadedSnap.World.PlayerControl)
            {
                Finish(false, $"save+reload check failed: mask=0x{reloadedMask:x3} map={reloadedSnap?.World.Map} ctrl={reloadedSnap?.World.PlayerControl}");
                yield break;
            }
            Debug.Log($"ffx selftest airship-helper: save+reload ok: cleared=0x000 reloaded=0x{reloadedMask:x3} map={landedMap} ({landedLevel}) ctrl={reloadedSnap.World.PlayerControl}");
            Finish(true, $"full ok: mask=0x{reloadedMask:x3}, landed map={landedMap} ({landedLevel}), save+reload ok, helperHiddenAfterLanding={!rt.IsWindowShown(ModId, ModId)}");
        }

        private static bool IsNewlyUnlockedDiscoverable(int map, int maskBefore)
        {
            return (map == 49 && (maskBefore & (1 << 0)) == 0)
                || (map == 258 && (maskBefore & (1 << 2)) == 0)
                || (map == 21 && ((maskBefore & (1 << 4)) == 0 || (maskBefore & (1 << 6)) == 0))
                || (map == 92 && (maskBefore & (1 << 5)) == 0)
                || (map == 22 && (maskBefore & (1 << 7)) == 0)
                || (map == 58 && (maskBefore & (1 << 8)) == 0)
                || (map == 254 && (maskBefore & (1 << 9)) == 0)
                || (map == 137 && (maskBefore & (1 << 10)) == 0);
        }

        private IEnumerator TapKey(GameHost host, int scan, float waitAfter)
        {
            double until = Time.realtimeSinceStartupAsDouble + 3.0;
            while (Time.realtimeSinceStartupAsDouble < until && !SelfTestInput.TapIfIdle(host, scan, 2))
                yield return null;
            yield return new WaitForSecondsRealtime(waitAfter);
        }

        private void DriveToNavMap(GameHost host, FfxGame game, Snapshot s, double now)
        {
            if (s.World.Map != 194 && s.World.Map != 255 && s.World.Map != 374)
            {
                if (Ui.Instance?.Messages.Choices is { Cursor: >= 0 } choices && now >= _nextTap)
                {
                    if (PressRow(choices, 1))
                    {
                        _nextTap = now + 1.2;
                        Debug.Log("ffx selftest airship-helper: clicked Save Sphere row-1 (Board airship)");
                        return;
                    }
                }
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State == 2 && m.Window == 2 && m.Text.Length > 0)
                    {
                        if (now >= _nextTap)
                        {
                            if (_navStep == 0)
                            {
                                if (SelfTestInput.TapIfIdle(host, DownScan, 2)) { _navStep = 1; _nextTap = now + 0.35; }
                            }
                            else if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) { _navStep = 0; _nextTap = now + 1.0; }
                        }
                        return;
                    }
                }
                if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading) return;
                if (StateView3D.Instance?.MapLevel != s.World.Level) return;
                if (!_loggedActors && PlayerAt(s, out _))
                {
                    _loggedActors = true;
                    foreach (var a in s.Actors)
                        if (a.Kind == 5) _stops.Add(GameStateView.FieldPoint(a.Position));
                }
                if (_stopIndex < _stops.Count)
                {
                    game.SetSpeed(1.5);
                    _walking = true;
                    StartCoroutine(WalkToPoint(host, _stops[_stopIndex++]));
                }
                else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
                {
                    _nextTap = now + 0.45;
                }
                return;
            }

            if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading)
            {
                if (!s.World.MapChange && !s.World.SceneLoading && now >= _nextTap && HasWaitingPlainMessage(s)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 1))
                    _nextTap = now + 0.35;
                return;
            }
            if (StateView3D.Instance?.MapLevel != s.World.Level) return;

            if (!_loggedActors && PlayerAt(s, out var playerPos))
            {
                _loggedActors = true;
                var candidates = new List<(float Dist, Vector3 Pos, int Id)>();
                foreach (var a in s.Actors)
                {
                    if (a.Kind != 2) continue;
                    var pos = GameStateView.FieldPoint(a.Position);
                    float d = Flat(pos - playerPos).magnitude;
                    if (d > 0.5f && d < 260f) candidates.Add((d, pos, a.Id));
                }
                candidates.Sort((a, b) => a.Id == 8449 ? -1 : b.Id == 8449 ? 1 : a.Dist.CompareTo(b.Dist));
                foreach (var c in candidates) _stops.Add(c.Pos);
            }
            if (_stopIndex < _stops.Count)
            {
                game.SetSpeed(1.5);
                _walking = true;
                StartCoroutine(WalkToPoint(host, _stops[_stopIndex++]));
            }
            else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
            {
                _nextTap = now + 0.45;
            }
        }

        private IEnumerator WalkToPoint(GameHost host, Vector3 goal)
        {
            var s0 = host.View.Current;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game.ClassicMapGameData(from), s0.World.Map);
            if (data?.Walk == null || !PlayerAt(s0, out var start))
            { _walking = false; Finish(false, $"{from} has no walkmesh or player"); yield break; }
            var way = Route(data.Walk, start, goal);
            if (way.Count == 0) { _walking = false; yield break; }

            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble, nextTalk = progressed + 0.25, arrivedAt = -1;
            bool flipped = false;
            while (!_done && host.View.Current is { } s)
            {
                if (s.World.Level != from || s.World.MapChange) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p)) { Steer(host, Vector3.zero, side); break; }
                if (now >= nextTalk && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2)) nextTalk = now + 0.35;
                float distToGoal = Flat(goal - p).magnitude;
                if (distToGoal < 10f)
                {
                    if (arrivedAt < 0) arrivedAt = now;
                    if (now - arrivedAt > 1.2) break;
                    Steer(host, Flat(goal - p), side);
                    yield return null;
                    continue;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = distToGoal + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (!flipped && now - progressed > 2.0) { flipped = true; side = -side; best = float.MaxValue; progressed = now; }
                else if (now - progressed > StallSeconds) break;
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
        }

        private bool CheckStall(Snapshot s, double now)
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ (ulong)s.World.Map) * 1099511628211UL;
            h = (h ^ (ulong)s.World.Story) * 1099511628211UL;
            h = (h ^ (s.World.PlayerControl ? 1UL : 0UL)) * 1099511628211UL;
            if (PlayerAt(s, out var p))
            {
                h = (h ^ (ulong)(int)Math.Round(p.x * 2)) * 1099511628211UL;
                h = (h ^ (ulong)(int)Math.Round(p.z * 2)) * 1099511628211UL;
            }
            if (!s.World.PlayerControl && s.World.Map != 0) h = (h ^ s.World.EventFrame) * 1099511628211UL;
            if (!_stall.Check(now, $"airship-helper map {s.World.Map}", unchecked((long)h), () => $"map={s.World.Map} level={s.World.Level} ctrl={s.World.PlayerControl}"))
                return false;
            Finish(false, _stall.Message);
            return true;
        }

        /// <summary>B399: the Primer Helper's NavMap window shows folded beside the Airship Helper, clear of the game's
        /// destination list on the left; unfolding it keeps both clear.</summary>
        private IEnumerator CheckPrimerWindow(ModRuntime rt, Action<bool> done)
        {
            double until = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < until && !rt.IsWindowShown(PrimerModId, PrimerModId)) yield return null;
            var pw = rt.Window(PrimerModId, PrimerModId);
            if (pw == null || !rt.IsWindowShown(PrimerModId, PrimerModId))
            {
                Finish(false, "primer-helper window missing on NavMap");
                done(false);
                yield break;
            }
            if (!pw.Collapsed) { Finish(false, "primer-helper window is not folded on arrival"); done(false); yield break; }
            string foldTitle = rt.DrawnTitle(PrimerModId, PrimerModId) ?? "";
            if (rt.DrawnFold(PrimerModId, PrimerModId) != false)
            {
                Finish(false, $"primer-helper window folded but is drawn as '{foldTitle}'");
                done(false);
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            if (!PrimerClear(rt, "folded")) { done(false); yield break; }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-01b-primers-folded.png"));

            rt.Host.ToggleFold(pw);
            yield return new WaitForSecondsRealtime(0.7f);
            if (pw.Collapsed) { Finish(false, "primer-helper window did not unfold"); done(false); yield break; }
            string openTitle = rt.DrawnTitle(PrimerModId, PrimerModId) ?? "";
            if (rt.DrawnFold(PrimerModId, PrimerModId) != true)
            {
                Finish(false, $"primer-helper window unfolded but is drawn as '{openTitle}'");
                done(false);
                yield break;
            }
            if (!PrimerClear(rt, "open")) { done(false); yield break; }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-01c-primers-open.png"));
            done(true);
        }

        private bool PrimerClear(ModRuntime rt, string state)
        {
            var p = rt.DrawnWorldBound(PrimerModId, PrimerModId);
            var a = rt.DrawnWorldBound(ModId, ModId);
            string title = rt.DrawnTitle(PrimerModId, PrimerModId);
            Debug.Log($"ffx selftest airship-helper: primers {state} title='{title}' bound={p} airship={a} screen={Screen.width}x{Screen.height}");
            if (p is not { } pb || a is not { } ab) { Finish(false, $"primer or airship window not drawn ({state})"); return false; }
            if (pb.Overlaps(ab)) { Finish(false, $"primer window {pb} overlaps the airship window {ab} ({state})"); return false; }
            // The game's destination list sits in the left part of the screen; UI Toolkit panel units differ from
            // pixels, so compare against the panel width the airship window's right edge implies.
            float panelWidth = Mathf.Max(ab.xMax, 1f);
            if (pb.xMin < panelWidth * 0.42f) { Finish(false, $"primer window {pb} reaches the game's list ({state})"); return false; }
            return true;
        }

        private IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest airship-helper: picture {path} ({tex.width}x{tex.height})");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            if (GameHost.Instance?.Game is { } game) ReleaseArrows(game);
            Debug.Log($"ffx selftest airship-helper: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private static byte[] WindowMessage(Snapshot s, int window)
        {
            if (s == null) return null;
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 2 && m.Window == window && m.Text.Length > 0) return m.Text;
            }
            return null;
        }

        private static bool IsLayerShown(Snapshot s, int id)
        {
            if (!s.Layers.Valid) return false;
            foreach (var e in s.Layers.Entries)
                if (e.Scene == s.Layers.Scene && e.Id == id && e.Shown) return true;
            return false;
        }

        private static int FindItemIndex(ModWindow w, ModItemKind kind)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Kind == kind) return i;
            return -1;
        }

        private static int FindButtonIndex(ModWindow w, string prefix)
        {
            for (int i = 0; i < w.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text.StartsWith(prefix, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private static bool PressRow(MenuList list, int row)
        {
            var element = list.Root.Q($"row-{row}");
            if (element == null || element.worldBound.width < 1) return false;
            var at = element.worldBound.center;
            var touch = new UnityEngine.Touch { fingerId = 0, phase = UnityEngine.TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
            using (var down = PointerDownEvent.GetPooled(touch, default)) { down.target = element; element.SendEvent(down); }
            touch.phase = UnityEngine.TouchPhase.Ended;
            using (var up = PointerUpEvent.GetPooled(touch, default)) { up.target = element; element.SendEvent(up); }
            return true;
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = GameStateView.FieldPoint(a.Position); return true; }
            position = Vector3.zero;
            return false;
        }

        private static bool HasWaitingPlainMessage(Snapshot s)
        {
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 2 && (m.Mode & 0x10) != 0 && (m.Mode & 0x22) == 0 && m.Choice < 0 && m.Text.Length > 0)
                    return true;
            }
            return false;
        }

        private static ulong BytesHash(byte[] bytes)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < bytes.Length; i++) h = (h ^ bytes[i]) * 1099511628211UL;
            return h;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow]).Value, down);
        }

        private void ReleaseArrows(FfxGame game)
        {
            for (int i = 0; i < _arrows.Length; i++)
            {
                if (!_arrows[i]) continue;
                _arrows[i] = false;
                if (ScanCode.Of(Arrows[i]) is int scan) game.ScanInput(scan, false);
            }
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);
    }
}
