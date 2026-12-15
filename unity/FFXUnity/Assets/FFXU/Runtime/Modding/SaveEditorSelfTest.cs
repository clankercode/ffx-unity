// FFXU (lane B416, save-editor-1): live self-check for the bundled save-editor mod on a late-game developer save.
// Exercises: Esc › Mods cheats-off collapsed/greyed edit sections vs cheats-on unlocked sections; party can_join off/on
// and front/reserve swap reflected in the Triangle menu's party list; Omega Ruins (omeg00) minigame + fixed chest flags
// opened, reloaded (room map icon & chest motion updated), minigame reset, reloaded again, saved in game, reloaded from
// that save, and verified persisted. Saves step stills for the lead.
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.PartyPicker;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B416 live check:
    /// <c>--selftest-save-editor --devsave=108 --mods --language=en --assume-focus --mute
    /// [--save-editor-shots=DIR]</c>.
    /// </summary>
    internal sealed class SaveEditorSelfTest : MonoBehaviour
    {
        private const string ModId = "save-editor";
        private const int TriangleScan = 0x10; // Q / Triangle
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d; // X
        private const int OmegaMap = 258; // omeg00
        private const double StallSeconds = 12.0;

        private string _folder = "", _bundled = "", _shotsDir = "";
        private bool _done;
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-save-editor") && GameSettings.Arg("selftest-save-editor") == null) return;
            var test = new GameObject("Save editor check").AddComponent<SaveEditorSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-save-editor-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-save-editor-bundled");
            string shots = GameSettings.Arg("save-editor-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "save-editor-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            try { test.Prepare(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing save-editor mod copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-save-editor-stores");
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, _shotsDir, Path.Combine(Paths.Data, "selftest-save-editor-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string toml = File.ReadAllText(Path.Combine(src, "mod.toml"));
            if (!toml.Contains("enabled = false")) throw new IOException("save-editor mod.toml lacks 'enabled = false'");
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(dst, "mod.toml"), toml.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(src, "main.lua"), Path.Combine(dst, "main.lua"));
        }

        private void Start()
        {
            if (_done) return;
            _input = new SelfTestInput("SaveEditor");
            var host = GameHost.Instance;
            if (host == null) { Finish(false, "no GameHost"); return; }
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;

            // 1. Wait for field control on devsave 108.
            yield return WaitFieldReady(host, -1, deadline, tapCutscene: false);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true })
            { Finish(false, "save-editor mod is not running"); yield break; }
            Log($"field ready: map={host.View.Current.World.Map} level={host.View.Current.World.Level}");

            // 2. Open Esc › Mods with AllowCheatMods OFF -> edit sections collapsed & greyed.
            yield return OpenModsPage(ui);
            if (_done) yield break;
            var page = ui.Pause.ModsViewForTest;
            yield return WaitFrames(4);
            if (!page.IsRichActions || !page.IsSectionLocked("party") || !page.IsSectionCollapsed("party")
                || !page.IsSectionLocked("omega-minigame") || !page.IsSectionCollapsed("omega-minigame")
                || !page.IsSectionLocked("omega-chests") || !page.IsSectionCollapsed("omega-chests")
                || page.IsSectionLocked("status"))
            {
                Finish(false, $"cheats-off section locking wrong: rich={page.IsRichActions}, partyLocked={page.IsSectionLocked("party")}, "
                    + $"partyCollapsed={page.IsSectionCollapsed("party")}, miniLocked={page.IsSectionLocked("omega-minigame")}");
                yield break;
            }
            yield return Shot("01-mod-cheats-off");
            Log("verified cheats-off: edit sections locked and collapsed");

            // 3. Turn AllowCheatMods ON -> edit sections unlock and expand immediately.
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !page.IsSectionLocked("party") && !page.IsSectionCollapsed("party"), 5.0);
            if (page.IsSectionLocked("party") || page.IsSectionCollapsed("party"))
            { Finish(false, "edit sections did not unlock when AllowCheatMods turned on"); yield break; }
            yield return WaitFrames(4);
            yield return Shot("02-mod-cheats-on");
            Log("verified cheats-on: edit sections unlocked and expanded");

            // 4. Party edits: remove Yuna (can_join=false), restore Yuna (can_join=true), swap Auron (2) into Front 2 (slot 1).
            var partyBefore = ReadParty(host.Game);
            if (partyBefore == null) { Finish(false, "SaveEditorState('party') failed"); yield break; }
            Log("party before: front=" + partyBefore["front"] + " reserve=" + partyBefore["reserve"]);

            // Click Remove on Yuna (row containing "Yuna", button index 4 = Remove)
            int yunaRow = FindRow(page, "Yuna");
            if (yunaRow < 0 || !page.ClickButtonForTest(yunaRow, 4))
            { Finish(false, $"could not click Remove on Yuna (row={yunaRow})"); yield break; }
            yield return Wait(() => IsCanJoin(host.Game, 1) == false, 5.0);
            if (IsCanJoin(host.Game, 1) != false) { Finish(false, "Yuna can_join did not become false"); yield break; }
            Log("Yuna removed (can_join=false); note=" + ModActions.Note);

            // Wait for Lua callback refresh so Yuna's row switches to [Join Party] (button 0)
            yield return Wait(() => { int r = FindRow(page, "Yuna"); return r >= 0 && page.RowButtonsForTest(r).Count == 1; }, 5.0);
            yunaRow = FindRow(page, "Yuna");
            if (yunaRow < 0 || !page.ClickButtonForTest(yunaRow, 0))
            { Finish(false, "could not click Join Party on Yuna"); yield break; }
            yield return Wait(() => IsCanJoin(host.Game, 1) == true, 5.0);
            if (IsCanJoin(host.Game, 1) != true) { Finish(false, "Yuna can_join did not return to true"); yield break; }
            Log("Yuna rejoined (can_join=true)");

            // Swap Auron (2) into Front 2 (button index 1 = Front 2)
            yield return Wait(() => { int r = FindRow(page, "Auron"); return r >= 0 && page.RowButtonsForTest(r).Count >= 2; }, 5.0);
            int auronRow = FindRow(page, "Auron");
            if (auronRow < 0 || !page.ClickButtonForTest(auronRow, 1))
            { Finish(false, $"could not click Front 2 on Auron (row={auronRow})"); yield break; }
            yield return Wait(() => FrontSlot(host.Game, 1) == 2, 5.0);
            if (FrontSlot(host.Game, 1) != 2) { Finish(false, "Auron did not move to front slot 1"); yield break; }
            var partyAfter = ReadParty(host.Game);
            Log("party after swap: front=" + partyAfter["front"] + " reserve=" + partyAfter["reserve"]);
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 5. Open Triangle field menu and verify PartyPicker matches the edited front line (slot 1 == Auron 2).
            host.TapUpdates(TriangleScan);
            yield return Wait(() => (host.View.Current?.Menus.MainMask & 2) != 0, 5.0);
            if ((host.View.Current?.Menus.MainMask & 2) == 0) { Finish(false, "Triangle menu did not open"); yield break; }
            yield return WaitUpdates(host, 6);
            var pickerBuf = new byte[PartyPickerState.WireBytes];
            var picker = new PartyPickerState();
            int plen = host.Game.PartyPickerState(pickerBuf);
            if (!picker.Decode(pickerBuf, plen) || picker.Rows < 3 || picker.Players[1] != 2)
            {
                Finish(false, $"Triangle menu PartyPicker did not match edit: decoded={plen}, rows={picker.Rows}, front=[{picker.Players[0]},{picker.Players[1]},{picker.Players[2]}]");
                yield break;
            }
            Log($"Triangle menu verified: rows={picker.Rows}, selectable={picker.Selectable}, partyMask={picker.PartyMask}, front=[{picker.Players[0]},{picker.Players[1]},{picker.Players[2]}]");
            yield return Shot("03-field-menu-party");

            // Close Triangle menu cleanly
            double closeUntil = Time.realtimeSinceStartupAsDouble + 8.0;
            while (((host.View.Current?.Menus.MainMask ?? 0) != 0) && Time.realtimeSinceStartupAsDouble < closeUntil)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 8);
            }
            if ((host.View.Current?.Menus.MainMask ?? 0) != 0) { Finish(false, "Triangle menu did not close"); yield break; }

            // 6. Warp to Omega Ruins (omeg00, map 258) from post-airship devsave 108.
            Log("warping to omeg00 (map 258, entrance 0)");
            if (!host.Game.RequestMapJump(OmegaMap, 0))
            { Finish(false, "map jump to omeg00 refused: " + host.Game.LastError); yield break; }
            yield return WaitFieldReady(host, OmegaMap, deadline, tapCutscene: true);
            if (_done) yield break;

            var map = FindAnyObjectByType<MapView>();
            if (map == null) { Finish(false, "no MapView in omeg00"); yield break; }
            yield return Wait(() => map.Showing, 8.0);
            yield return Wait(() => { var c = CountLiveChests(host); return c.Closed + c.Opened >= 13; }, 5.0);
            var beforeChests = CountLiveChests(host);
            Log($"omeg00 chests before edit: closed={beforeChests.Closed} opened={beforeChests.Opened}");
            if (beforeChests.Closed + beforeChests.Opened < 13)
            { Finish(false, $"expected 13 chests in omeg00, saw closed={beforeChests.Closed} opened={beforeChests.Opened}"); yield break; }
            yield return CaptureRoomMap(map, "04-omeg00-map-before");

            // 7. Open Save Editor: set omeg00_south (minigame cluster 1, 2 chests) and omeg00_center (1 chest) to Opened.
            yield return OpenModsPage(ui);
            if (_done) yield break;
            page = ui.Pause.ModsViewForTest;
            yield return WaitFrames(4);
            int southRow = FindRow(page, "South Alcove");
            if (southRow < 0 || !page.ClickButtonForTest(southRow, 0))
            { Finish(false, $"could not click Set Opened on South Alcove (row={southRow})"); yield break; }
            yield return Wait(() => IsChestOpenedFlag(host.Game, "omeg00_south") == true, 5.0);
            int centerRow = FindRow(page, "Center Platform");
            if (centerRow < 0 || !page.ClickButtonForTest(centerRow, 0))
            { Finish(false, $"could not click Set Opened on Center Platform (row={centerRow})"); yield break; }
            yield return Wait(() => IsChestOpenedFlag(host.Game, "omeg00_center") == true, 5.0);
            Log("set omeg00_south=opened and omeg00_center=opened");
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 8. Reload omeg00 and verify 3 opened chests (2 South Alcove minigame + 1 Center Platform) on live actors & map!
            if (!host.Game.RequestMapJump(OmegaMap, 0))
            { Finish(false, "reload omeg00 refused: " + host.Game.LastError); yield break; }
            yield return WaitFieldReady(host, OmegaMap, deadline, tapCutscene: true);
            if (_done) yield break;
            yield return Wait(() => map.Showing, 8.0);
            yield return Wait(() => { var c = CountLiveChests(host); return c.Closed + c.Opened >= 13; }, 5.0);
            var openedChests = CountLiveChests(host);
            Log($"omeg00 chests after opening south+center & reload: closed={openedChests.Closed} opened={openedChests.Opened}");
            if (openedChests.Opened != beforeChests.Opened + 3)
            { Finish(false, $"expected opened={beforeChests.Opened + 3}, got opened={openedChests.Opened} closed={openedChests.Closed}"); yield break; }
            yield return CaptureRoomMap(map, "05-omeg00-map-opened");

            // 9. Reset all 4 minigame clusters (clears omeg00_south while keeping omeg00_center opened), reload omeg00, verify!
            yield return OpenModsPage(ui);
            if (_done) yield break;
            page = ui.Pause.ModsViewForTest;
            yield return WaitFrames(4);
            int resetRow = FindRow(page, "All 4 Clusters");
            if (resetRow < 0 || !page.ClickButtonForTest(resetRow, 0))
            { Finish(false, $"could not click Reset All 4 (row={resetRow})"); yield break; }
            yield return Wait(() => IsChestOpenedFlag(host.Game, "omeg00_south") == false, 5.0);
            if (IsChestOpenedFlag(host.Game, "omeg00_center") != true)
            { Finish(false, "Reset All 4 unexpectedly cleared omeg00_center"); yield break; }
            Log("reset all 4 minigame clusters (omeg00_south=closed, omeg00_center still opened)");
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            if (!host.Game.RequestMapJump(OmegaMap, 0))
            { Finish(false, "second reload omeg00 refused: " + host.Game.LastError); yield break; }
            yield return WaitFieldReady(host, OmegaMap, deadline, tapCutscene: true);
            if (_done) yield break;
            yield return Wait(() => map.Showing, 8.0);
            yield return Wait(() => { var c = CountLiveChests(host); return c.Closed + c.Opened >= 13; }, 5.0);
            var resetChests = CountLiveChests(host);
            Log($"omeg00 chests after minigame reset & reload: closed={resetChests.Closed} opened={resetChests.Opened}");
            if (resetChests.Opened != beforeChests.Opened + 1)
            { Finish(false, $"expected opened={beforeChests.Opened + 1} after minigame reset, got opened={resetChests.Opened} closed={resetChests.Closed}"); yield break; }
            yield return CaptureRoomMap(map, "06-omeg00-map-reset");

            // 10. Save in game, reload that save, and confirm both party & Omega chest edits stayed!
            yield return Wait(() => host.Game.SaveAvailability == 1 && !ui.SaveBusy, 8.0);
            if (host.Game.SaveAvailability != 1 || ui.SaveBusy)
            { Finish(false, $"save not available (avail={host.Game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
            ui.SaveHere(host.Game);
            if (!ui.SaveBusy) { Finish(false, "SaveHere did not start: " + host.Game.LastError); yield break; }
            yield return Wait(() => !ui.SaveBusy, 15.0);
            if (ui.SaveBusy) { Finish(false, "SaveHere timed out"); yield break; }
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry))
            { Finish(false, "saved slot not found or LoadSave refused"); yield break; }
            Log("reloading saved game: " + entry.Label + " (" + entry.File + ")");
            yield return WaitUpdates(host, 10);
            yield return WaitFieldReady(host, OmegaMap, deadline, tapCutscene: false);
            if (_done) yield break;
            yield return Wait(() => map.Showing, 8.0);
            yield return Wait(() => { var c = CountLiveChests(host); return c.Closed + c.Opened >= 13; }, 5.0);
            var reloadedChests = CountLiveChests(host);
            int front1 = FrontSlot(host.Game, 1);
            bool? centerPersisted = IsChestOpenedFlag(host.Game, "omeg00_center");
            bool? southPersisted = IsChestOpenedFlag(host.Game, "omeg00_south");
            Log($"after save+reload: front[1]={front1}, omeg00_center={centerPersisted}, omeg00_south={southPersisted}, chests closed={reloadedChests.Closed} opened={reloadedChests.Opened}");
            if (front1 != 2 || centerPersisted != true || southPersisted != false || reloadedChests.Opened != beforeChests.Opened + 1)
            {
                Finish(false, $"edits did not persist after save+reload: front[1]={front1}, center={centerPersisted}, south={southPersisted}, opened={reloadedChests.Opened}");
                yield break;
            }
            yield return CaptureRoomMap(map, "07-after-save-reload");

            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"cheats-off lock/unlock ok; party remove+rejoin+swap reflected in Triangle menu; omeg00 chests {beforeChests.Opened}->{openedChests.Opened}->{resetChests.Opened}; save+reload persisted (front[1]=Auron, center=opened, south=closed); stills in {_shotsDir}");
        }

        private IEnumerator WaitFieldReady(GameHost host, int expectMap, double deadline, bool tapCutscene)
        {
            double since = -1;
            double lastTap = 0;
            bool leftOnce = expectMap < 0;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"timed out waiting for field ready (expectMap={expectMap}, cur={host.View.Current?.World.Map})"); yield break; }
                var s = host.View.Current;
                if (s != null && (!s.World.PlayerControl || s.World.MapLoading || s.World.MapChange)) leftOnce = true;
                bool mapOk = expectMap < 0 || (s != null && s.World.Map == expectMap);
                bool ready = s != null && s.Save.Valid && mapOk && s.World.PlayerControl && !s.World.Battle
                    && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu;
                if (ready && (leftOnce || expectMap < 0))
                {
                    if (since < 0) since = now;
                    if (now - since > 1.0) break;
                }
                else
                {
                    since = -1;
                    if (tapCutscene && s != null && mapOk && !s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange
                        && now - lastTap > 0.35 && SelfTestInput.TapIfIdle(host, ConfirmScan))
                        lastTap = now;
                }
                yield return null;
            }
        }

        private IEnumerator OpenModsPage(Ui ui)
        {
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open Esc menu"); yield break; }
            for (int i = 0; i < 12 && ui.Pause.Cursor != (int)PauseView.HomeRow.Mods; i++) yield return _input.Tap(Key.UpArrow);
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Mods) { Finish(false, "Mods row unreachable"); yield break; }
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            if (ui.Pause.Screen != "Mods") { Finish(false, "Mods page did not open"); yield break; }
        }

        private IEnumerator CloseEscMenu(Ui ui)
        {
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);
            yield return Wait(() => !ui.Pause.Blocking, 3.0);
            if (ui.Pause.Blocking) Finish(false, "Esc menu did not close");
            yield return WaitFrames(6);
        }

        private IEnumerator CaptureRoomMap(MapView map, string name)
        {
            bool savedFog = UserSettings.Current.Minimap.FogOfWar;
            UserSettings.Current.Minimap.FogOfWar = false;
            map.NotifyFogSettingChanged();
            map.ForcedProgress = 1f;
            yield return WaitFrames(8);
            yield return Shot(name);
            map.ForcedProgress = null;
            UserSettings.Current.Minimap.FogOfWar = savedFog;
            map.NotifyFogSettingChanged();
            yield return WaitFrames(4);
        }

        private static (int Closed, int Opened) CountLiveChests(GameHost host)
        {
            int closed = 0, opened = 0;
            if (host.View.Current is not { } s) return (0, 0);
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (!MapMarkers.Present(a)) continue;
                var kind = MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion);
                if (kind == MarkerKind.Chest) closed++;
                else if (kind == MarkerKind.OpenedChest) opened++;
            }
            return (closed, opened);
        }

        private static JObject ReadParty(FfxGame game)
        {
            if (game == null || !game.SaveEditorState("party", out string json)) return null;
            return JObject.Parse(json);
        }

        private static bool? IsCanJoin(FfxGame game, int chr)
        {
            var p = ReadParty(game);
            if (p?["members"] is not JArray arr) return null;
            foreach (var m in arr)
                if ((int?)m["index"] == chr) return (bool?)m["can_join"];
            return null;
        }

        private static int FrontSlot(FfxGame game, int slot)
        {
            var p = ReadParty(game);
            if (p?["front"] is not JArray arr || slot < 0 || slot >= arr.Count) return -1;
            return arr[slot].Type == JTokenType.Integer ? (int)arr[slot] : -1;
        }

        private static bool? IsChestOpenedFlag(FfxGame game, string id)
        {
            if (game == null || !game.SaveEditorState("omega", out string json)) return null;
            var root = JObject.Parse(json);
            if (root["chests"] is not JArray arr) return null;
            foreach (var c in arr)
                if ((string)c["id"] == id) return (bool?)c["opened"];
            return null;
        }

        private static int FindRow(ModActionsView page, string needle)
        {
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains(needle)) return i;
            return -1;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                File.WriteAllBytes(Path.Combine(_shotsDir, name + ".png"), tex.EncodeToPNG());
                Destroy(tex);
            }
        }

        private static IEnumerator Wait(Func<bool> ready, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static IEnumerator WaitUpdates(GameHost host, int n)
        {
            long start = host.View.Current?.Update ?? 0;
            double until = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while ((host.View.Current?.Update ?? 0) < start + n && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static void Log(string msg) => Debug.Log("ffx selftest save-editor: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            _input?.Dispose();
            Debug.Log($"ffx selftest save-editor: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
