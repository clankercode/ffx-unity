// FFXU (lane B365, primer-scan): live self-check for the bundled primer-helper mod on a developer save with some primers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Saves;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B365 live check:
    /// <c>--selftest-primer-helper --devsave=N --mods --assume-focus [--primer-shots=DIR] [--primer-prefix=PREFIX]
    /// [--primer-lines=K] [--primer-seconds=S]</c>.
    /// On developer save N (some primers known) it writes four more saves made from the game's own packed save of it
    /// with other primer words (slots 200 and 250 in the Anywhere book, 472 and the autosave in the Classic book: beyond
    /// the game's own list), scans through the mod API, checks the bundled <c>primer-helper</c> window, the
    /// cheat-mods-off refusal, "Learn all primers from my saves" and "Learn all 26", quick-saves, reloads and checks the
    /// letters stay; with <c>--primer-lines=K</c> it then plays the save's scene and wants K Al Bhed lines drawn with
    /// every letter known.
    /// Lane B396: with <c>--primer-copies=N</c> it writes N more copies of the save (Anywhere slots 1000 and up), scans
    /// them from Esc › Mods (the menu open) and again with the window's own button, wants Primer Helper still running
    /// with its rows bounded, then trips a small test mod's budget and pictures Esc › Mods › Logs
    /// (<c>{prefix}-06-logs.png</c>) with both mods' lines.
    /// </summary>
    [DefaultExecutionOrder(210)]
    internal sealed class PrimerHelperSelfTest : MonoBehaviour
    {
        private const string ModId = "primer-helper";
        private const int ConfirmScan = 0x1c;

        private string _folder = "", _bundled = "", _shotsDir = "", _prefix = "primer-helper";
        private bool _done, _started;
        private double _begun, _nextTap;
        private int _wantLines, _lineSeconds = 60, _copies;
        private const string SlowId = "slow-poke";
        private readonly MessageWindows _windows = new MessageWindows();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-primer-helper") && GameSettings.Arg("selftest-primer-helper") == null)
                return;
            var test = new GameObject("Primer helper check").AddComponent<PrimerHelperSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            if (GameSettings.Arg("data-dir") == null)
            {
                test.Finish(false, "an explicit --data-dir is required: this check writes saves, the Classic autosave among them");
                return;
            }
            test._folder = Path.Combine(Paths.Data, "selftest-primer-helper-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-primer-helper-bundled");
            string shots = GameSettings.Arg("primer-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "primer-helper-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            string prefix = GameSettings.Arg("primer-prefix");
            if (!string.IsNullOrEmpty(prefix)) test._prefix = prefix;
            test._wantLines = GameSettings.Int("primer-lines", 0);
            test._lineSeconds = GameSettings.Int("primer-seconds", 60);
            test._copies = GameSettings.Int("primer-copies", 0);
            try { test.Prepare(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the bundled mod copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-primer-helper-stores");
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, Path.Combine(Paths.Data, "selftest-primer-helper-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
            string toml = Path.Combine(dst, "mod.toml");
            string text = File.ReadAllText(toml);
            // lane B396: Primer Helper is on by default now; an older copy (off by default) is switched on here
            if (text.Contains("enabled = false")) File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
            else if (!text.Contains("enabled = true")) throw new IOException("primer-helper/mod.toml has no 'enabled' line");
            if (_copies > 0)
            {
                // lane B396: a developer's mod whose one action loops past its budget, for the Logs page's stopped line
                string slow = Path.Combine(_folder, SlowId);
                Directory.CreateDirectory(slow);
                File.WriteAllText(Path.Combine(slow, "mod.toml"),
                    "id = \"" + SlowId + "\"\nname = \"Slow Poke\"\nversion = \"1.0\"\napi = 23\n");
                File.WriteAllText(Path.Combine(slow, "main.lua"),
                    "ffxu.log('ready: its action loops past its budget')\n"
                    + "ffxu.menu.action('loop', 'Loop forever', function() while true do end end)\n");
            }
        }

        private void Awake() => _begun = Time.realtimeSinceStartupAsDouble;

        private static double Now() => Time.realtimeSinceStartupAsDouble;

        private static bool InField(GameHost host)
        {
            if (host.View.Current is not { } s) return false;
            return s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && s.Menus.MainMask == 0 && !s.Menus.EscMenu;
        }

        /// <summary>Confirms a message the game waits on, as a player does (at most one press every 0.8 s).</summary>
        private bool ConfirmWaiting(GameHost host)
        {
            var s = host.View.Current;
            if (s == null || Now() < _nextTap) return false;
            if (!s.Messages.Exists(m => m.State == 2 && (m.Mode & 0x10) != 0)) return false;
            if (!SelfTestInput.TapIfIdle(host, ConfirmScan)) return false;
            _nextTap = Now() + 0.8;
            return true;
        }

        private void LateUpdate()
        {
            if (_done || _started) return;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance == null) return;
            var s = host.View.Current;
            if (s == null) return;
            if (Now() - _begun > 120.0)
            {
                Finish(false, $"timed out before the game ran (map {s.World.Map}, story {s.World.Story})");
                return;
            }
            if (s.World.Map == 0 || s.World.Map == 23 || s.World.MapLoading || game.PrimersKnown() < 0) return;
            _started = true;
            StartCoroutine(Run(host, game));
        }

        private IEnumerator Run(GameHost host, FfxGame game)
        {
            var ui = Ui.Instance;
            string log = "ffx selftest primer-helper: ";

            // 0. free control in the field, and the developer save's own primers
            double until = Now() + 60;
            while (Now() < until && !InField(host))
            {
                ConfirmWaiting(host);
                yield return null;
            }
            if (!InField(host))
            {
                Finish(false, $"free control in the field did not come in 60 s (map {host.View.Current?.World.Map}, battle {host.View.Current?.World.Battle})");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            int known0 = game.PrimersKnown();
            var s0 = host.View.Current;
            Debug.Log(log + $"field map={s0.World.Map} level={s0.World.Level} known=0x{(uint)known0:x7} ({Primers.Count((uint)known0)} of 26)");
            if (known0 <= 0 || (uint)known0 == Primers.All)
            {
                Finish(false, $"this developer save knows 0x{(uint)known0:x7}: the check wants one with some primers");
                yield break;
            }

            // 1. saves beyond the game's own list, made from the game's packed save of this developer save
            byte[] packed = new byte[SaveLibrary.SaveSize], text = new byte[2048];
            if (!game.RequestSavePack()) { Finish(false, "the game refused to pack its save: " + game.LastError); yield break; }
            until = Now() + 5;
            int code = 0;
            while (Now() < until && (code = game.TakeSavePack(packed, text)) == 0) yield return null;
            if (code != 1) { Finish(false, $"the save pack failed (code {code}): {FfxGame.SaveResponseText(text)}"); yield break; }
            uint packedBits = Primers.Decode(packed);
            if (packedBits != (uint)known0)
            {
                Finish(false, $"the packed save's primer word is 0x{packedBits:x7}, the game's is 0x{(uint)known0:x7}");
                yield break;
            }
            WriteSave(false, 200, packed, 0x0000_007f);      // Anywhere book: Primer I..VII
            WriteSave(false, 250, packed, 0x01ff_ffff);     // Anywhere book: Primer I..XXV
            WriteSave(true, 472, packed, 0x0000_0007);      // Classic book: Primer I..III
            WriteSave(true, 0, packed, 0x0180_0000);        // the Classic autosave: Primer XXIV and XXV
            uint union = (uint)known0 | 0x0000_007fu | 0x01ff_ffffu | 0x0000_0007u | 0x0180_0000u;
            if ((union & (1u << 25)) != 0 || (union & ~(uint)known0) == 0)
            {
                Finish(false, "this developer save already knows every primer the test saves hold");
                yield break;
            }

            // 2. the scan of every save: the bundled mod's own Esc > Mods action; its event brings the mod the result
            var rt = ModRuntime.Instance;
            if (rt == null) { Finish(false, "the mod runtime is not running (pass --mods)"); yield break; }
            string scanAction = rt.Host.RunAction(ModId, "scan-saves");
            if (scanAction != null) { Finish(false, "scan-saves: " + scanAction); yield break; }
            until = Now() + 15;
            PrimerScanResult scan = null;
            while (Now() < until && (scan = rt.TakeFinishedPrimerScan(true)) == null) yield return null;
            if (scan == null) { Finish(false, "the scan did not finish in 15 s"); yield break; }
            yield return null;   // the tick's own ScanEvents hands the result to the mods before they draw again
            Debug.Log(log + $"scanned {scan.Scanned} saves in {scan.Milliseconds} ms ({scan.BytesRead} bytes read): union 0x{scan.Union:x7} ({scan.UnionCount} of 26), best {string.Join(", ", Best(scan))}{(scan.Error != null ? ", error: " + scan.Error : "")}");
            if (scan.Error != null) { Finish(false, "the scan failed: " + scan.Error); yield break; }
            if (scan.Union != union || scan.Scanned < 4)
            {
                Finish(false, $"the scan found union 0x{scan.Union:x7} in {scan.Scanned} saves, wanted 0x{union:x7} in at least 4");
                yield break;
            }
            var names = new StringBuilder("|");
            foreach (var row in scan.Saves) names.Append(row.Name).Append('|');
            foreach (string want in new[] { "Save 200", "Save 250", "Save 472", "Autosave" })
                if (names.ToString().IndexOf(want + "|", StringComparison.Ordinal) < 0)
                {
                    Finish(false, $"the scan does not list {want}: {names}");
                    yield break;
                }

            if (_copies > 0)
            {
                string why = null;
                yield return ManySaves(rt, ui, host, game, packed, union, w => why = w);
                if (why != null) { Finish(false, why); yield break; }
                if (_done) yield break;
            }

            // 3. the bundled mod's window (pinned from Esc › Mods)
            string actionError = rt.Host.RunAction(ModId, "toggle-window");
            if (actionError != null) { Finish(false, "toggle-window: " + actionError); yield break; }
            until = Now() + 5;
            while (Now() < until && !rt.IsWindowShown(ModId, ModId)) yield return null;
            var win = rt.Window(ModId, ModId);
            if (win == null || !rt.IsWindowShown(ModId, ModId)) { Finish(false, "the primer-helper window did not open"); yield break; }
            yield return new WaitForSecondsRealtime(0.5f);
            string wantTitle = $"Al Bhed Primers ({Primers.Count((uint)known0)}/26)";
            string title = rt.DrawnTitle(ModId, ModId);
            Debug.Log(log + $"window '{title}' screen={Screen.width}x{Screen.height} rows: {Rows(win)}");
            if (title != wantTitle) { Finish(false, $"window title is '{title}', wanted '{wantTitle}'"); yield break; }
            int listIdx = FindItemIndex(win, ModItemKind.List);
            // Save 250 (I..XXV) and the Classic autosave (XXIV, XXV) always hold missing letters; Save 200 (I..VII) and
            // Save 472 (I..III) hold none for a save that knows those already
            if (listIdx < 0 || win.Items[listIdx].Rows.Count < 2)
            {
                Finish(false, "the window lists fewer than 2 saves holding a missing primer: " + Rows(win));
                yield break;
            }
            if (!win.Items[listIdx].Rows[0].StartsWith("Save 250 (", StringComparison.Ordinal))
            {
                Finish(false, $"the first row is '{win.Items[listIdx].Rows[0]}', not the save holding the most");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-01-window.png"));

            // B399: the guide under the readout opens a region (its first row) to show where its missing primers are
            int guideIdx = FindItemById(win, "guide-regions");
            if (guideIdx < 0) { Finish(false, "no guide regions list: " + Rows(win)); yield break; }
            rt.Host.Click(win, guideIdx, 1);
            until = Now() + 5;
            while (Now() < until && FindItemByIdPrefix(win, "guide-", "guide-regions", "guide-rest", "guide-known", "guide-more") < 0)
                yield return null;
            if (FindItemByIdPrefix(win, "guide-", "guide-regions", "guide-rest", "guide-known", "guide-more") < 0)
            {
                Finish(false, "opening a guide region showed no primer: " + Rows(win));
                yield break;
            }
            int firstPrimer = FindItemByIdPrefix(win, "guide-", "guide-regions", "guide-rest", "guide-known", "guide-more");
            if (firstPrimer != FindItemById(win, "guide-regions") + 1)
            {
                Finish(false, "the open region's primers are not right under its row: " + Rows(win));
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.4f);
            Debug.Log(log + "guide open rows: " + Rows(win));
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-01g-guide-open.png"));
            guideIdx = FindItemById(win, "guide-regions");
            if (guideIdx >= 0) rt.Host.Click(win, guideIdx, 1);   // closed again: the later steps see the readout
            yield return new WaitForSecondsRealtime(0.2f);

            // 4. Allow cheat mods OFF: refused with one toast, the letters unchanged
            int learnSavesIdx = FindButtonIndex(win, "Learn all primers from my saves");
            if (learnSavesIdx < 0) { Finish(false, "no 'Learn all primers from my saves' button: " + Rows(win)); yield break; }
            if (!Clickable(rt, win, learnSavesIdx)) { Finish(false, "the learn button is covered by another layer"); yield break; }
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;
            yield return new WaitForSecondsRealtime(0.4f);
            int toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, learnSavesIdx);
            yield return new WaitForSecondsRealtime(0.6f);
            if (game.PrimersKnown() != known0) { Finish(false, "the cheat-off refusal changed the letters"); yield break; }
            string refused = rt.Toasts.Count > 0 ? rt.Toasts[rt.Toasts.Count - 1] : "";
            string wantToast = "Primer Helper: " + ModHost.CheatsOffToast;
            if (rt.Toasts.Count != toastsBefore + 1 || refused != wantToast)
            {
                Finish(false, $"expected one refusal toast '{wantToast}', got {rt.Toasts.Count - toastsBefore} (last '{refused}')");
                yield break;
            }
            // The toast shows whole on the screen's own pickup feed: its row is no wider than the feed's one line
            int toastRow = -1;
            for (int i = 0; i < ui.Pickups.Count; i++) if (ui.Pickups.RowText(i) == refused) toastRow = i;
            float width = toastRow < 0 ? -1 : ui.Pickups.RowTextWidth(toastRow);
            Debug.Log(log + $"cheat-off refused cleanly: '{refused}' ({width:0} px of {PickupFeed.TextMaxWidth:0} on screen)");
            if (width < 0 || width > PickupFeed.TextMaxWidth)
            {
                Finish(false, $"the refusal toast '{refused}' does not show whole: {width:0} px, a pickup feed row shows {PickupFeed.TextMaxWidth:0}");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-02-refused.png"));

            // 5. Allow cheat mods ON: learn everything the saves hold
            UserSettings.Current.AllowCheatMods = true;
            yield return new WaitForSecondsRealtime(0.4f);
            toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, learnSavesIdx);
            until = Now() + 8;
            while (Now() < until && (game.PrimersKnown() != (int)union || rt.Toasts.Count <= toastsBefore)) yield return null;
            if (game.PrimersKnown() != (int)union || rt.Toasts.Count != toastsBefore + 1)
            {
                Finish(false, $"learning from the saves failed: known=0x{(uint)game.PrimersKnown():x7} (wanted 0x{union:x7}), toast delta={rt.Toasts.Count - toastsBefore}");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log(log + $"learned from the saves: known=0x{(uint)game.PrimersKnown():x7} toast='{rt.Toasts[rt.Toasts.Count - 1]}' title='{rt.DrawnTitle(ModId, ModId)}'");
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-03-from-saves.png"));

            // 6. Learn all 26: the window says so plainly
            int learnAllIdx = FindButtonIndex(win, "Learn all 26");
            if (learnAllIdx < 0) { Finish(false, "no 'Learn all 26' button: " + Rows(win)); yield break; }
            toastsBefore = rt.Toasts.Count;
            rt.Host.Click(win, learnAllIdx);
            until = Now() + 8;
            while (Now() < until && (game.PrimersKnown() != (int)Primers.All || rt.Toasts.Count <= toastsBefore)) yield return null;
            if (game.PrimersKnown() != (int)Primers.All || rt.Toasts.Count != toastsBefore + 1)
            {
                Finish(false, $"learning all 26 failed: known=0x{(uint)game.PrimersKnown():x7}, toast delta={rt.Toasts.Count - toastsBefore}");
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            string rows = Rows(win);
            Debug.Log(log + $"learned all 26: toast='{rt.Toasts[rt.Toasts.Count - 1]}' title='{rt.DrawnTitle(ModId, ModId)}' rows: {rows}");
            if (!rows.Contains("[All 26 primers known.]")) { Finish(false, "the window does not say all 26 are known: " + rows); yield break; }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-04-all-26.png"));

            // 7. quick save, reload: the letters stay
            var library = ui.SaveLibrary;
            int quickBefore = library.ReadManagedEntries().Count;
            ui.QuickSaveKey(game);
            if (!ui.SaveBusy) { Finish(false, "the quick save did not start: " + ui.SaveNotice); yield break; }
            until = Now() + 15;
            while (Now() < until && ui.SaveBusy) yield return null;
            var quicks = library.ReadManagedEntries();
            if (ui.SaveBusy || quicks.Count <= quickBefore)
            {
                Finish(false, $"the quick save did not land ({quicks.Count} quick saves, were {quickBefore}): {ui.SaveNotice}");
                yield break;
            }
            SaveEntry quick = quicks[0];
            uint inFile = Primers.Decode(library.Load(quick));
            Debug.Log(log + $"quick save {quick.ShortName} holds primers 0x{inFile:x7} ({Primers.Count(inFile)} of 26)");
            if (inFile != Primers.All) { Finish(false, $"the quick save holds 0x{inFile:x7}, not all 26"); yield break; }
            yield return new WaitForSecondsRealtime(1.5f);
            if (!ui.LoadSave(quick)) { Finish(false, "the load did not start (busy " + ui.SaveBusy + ")"); yield break; }
            until = Now() + 120;
            while (Now() < until && ui.SaveBusy) yield return null;
            int lines = 0;
            var seen = new HashSet<string>();
            // The reloaded scene runs on from the save's point: its Al Bhed lines come while free control comes back,
            // and for --primer-seconds after it. Every one must be drawn as stored now, with all 26 letters known.
            until = Now() + 120 + _lineSeconds;
            double fieldSince = 0;
            while (Now() < until)
            {
                if (InField(host))
                {
                    if (fieldSince == 0) fieldSince = Now();
                    if (_wantLines == 0 || lines >= _wantLines || Now() - fieldSince > _lineSeconds) break;
                }
                if (_wantLines > 0 && lines < _wantLines)
                {
                    var sv = host.View.Current;
                    if (sv != null && !sv.World.MapLoading && game.ReadMessageWindows(sv.Update, _windows))
                    {
                        foreach (var m in sv.Messages)
                        {
                            if (m.Window >= MessageWindows.Count || m.State != 2) continue;
                            var frame = _windows.Frames[m.Window];
                            if (!frame.AlBhed) continue;
                            string drawn = MessageView.Clean(ui.GameText.Message(sv, m));
                            string stored = MessageView.Clean(ui.GameText.Decoded(m.Text));
                            if (!seen.Add(m.Window + ":" + stored)) continue;
                            Debug.Log(log + $"Al Bhed line: letters 0x{_windows.AlBhedLetters:x7}: drawn \"{drawn.Replace('\n', ' ')}\" stored \"{stored.Replace('\n', ' ')}\"");
                            if (_windows.AlBhedLetters != Primers.All)
                            {
                                Finish(false, $"an Al Bhed line is drawn with letters 0x{_windows.AlBhedLetters:x7} known, not all 26");
                                yield break;
                            }
                            if (drawn != stored)
                            {
                                Finish(false, $"an Al Bhed line is still translated with every letter known: drawn \"{drawn}\" stored \"{stored}\"");
                                yield break;
                            }
                            lines++;
                            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-05-albhed-{lines}.png"));
                            if (lines >= _wantLines) break;
                        }
                    }
                }
                ConfirmWaiting(host);
                yield return null;
            }
            if (!InField(host)) { Finish(false, "free control in the field did not come back after the load"); yield break; }
            yield return new WaitForSecondsRealtime(0.5f);
            int known1 = game.PrimersKnown();
            uint shown = 0;
            for (int tries = 0; tries < 10 && shown == 0; tries++)
            {
                var sv = host.View.Current;
                if (sv != null && game.ReadMessageWindows(sv.Update, _windows)) shown = _windows.AlBhedLetters;
                if (shown == 0) yield return null;
            }
            Debug.Log(log + $"after the quick save and reload: known=0x{(uint)known1:x7} ({Primers.Count((uint)known1)} of 26); the game's message-window read holds letters 0x{shown:x7} (filled while Al Bhed text is drawn)");
            if (known1 != (int)Primers.All)
            {
                Finish(false, $"the letters did not stay learned through quick save and reload: 0x{(uint)known1:x7}");
                yield break;
            }
            if (_wantLines > 0 && lines < _wantLines)
            {
                Finish(false, $"only {lines} of {_wantLines} Al Bhed line(s) in the reloaded scene");
                yield break;
            }

            Finish(true, $"developer save: 0x{(uint)known0:x7} known; scanned {scan.Scanned} saves in {scan.Milliseconds} ms ({scan.BytesRead} bytes), union 0x{union:x7} ({scan.UnionCount}); "
                + (_copies > 0 ? _manyNote + "; " : "")
                + $"learned from the saves and all 26 (0x{(uint)known1:x7}) after cheat-off refusal; quick save {quick.ShortName} + reload keeps all 26; "
                + $"{lines} Al Bhed line(s) drawn in full; pictures in {_shotsDir}");
        }

        private string _manyNote = "";

        /// <summary>
        /// Lane B396: <see cref="_copies"/> more copies of the save, scanned from Esc › Mods (the menu open) and with the
        /// window's own button; Primer Helper keeps running, its rows bounded; then Slow Poke is stopped for its budget and
        /// Esc › Mods › Logs is pictured. Sets <paramref name="fail"/> on a failure.
        /// </summary>
        private IEnumerator ManySaves(ModRuntime rt, Ui ui, GameHost host, FfxGame game, byte[] packed, uint union, Action<string> fail)
        {
            string log = "ffx selftest primer-helper: ";
            var helper = rt.Host.Find(ModId);
            if (helper == null || !helper.Running) { fail("Primer Helper is not running before the copies: " + helper?.Error); yield break; }
            for (int i = 0; i < _copies; i++) WriteSave(false, 1000 + i, packed, 0x0000_007f | (1u << (i % 25)));
            Debug.Log(log + $"wrote {_copies} copies (Anywhere slots 1000..{999 + _copies})");

            // a. from Esc › Mods: the menu is open while the scan runs and its result comes
            ui.Pause.Open(host, game, false);
            double until = Now() + 5;
            while (Now() < until && !ui.Pause.Blocking) yield return null;
            if (!ui.Pause.Blocking) { fail("the Esc menu did not open"); yield break; }
            ui.Pause.SelectHome(PauseView.HomeRow.Mods);
            yield return null;
            if (ui.Pause.Screen != "Mods") { fail("Esc › Mods did not open: " + ui.Pause.Screen); yield break; }
            // TakeFinishedPrimerScan(true) is a look at the last finished scan: wait for one that is not the earlier one
            PrimerScanResult before = rt.TakeFinishedPrimerScan(true), scan = null;
            string started = rt.Host.RunAction(ModId, "scan-saves");
            if (started != null) { fail("Esc › Mods scan: " + started); yield break; }
            until = Now() + 120;
            while (Now() < until && ((scan = rt.TakeFinishedPrimerScan(true)) == null || ReferenceEquals(scan, before))) yield return null;
            if (ReferenceEquals(scan, before)) scan = null;
            if (scan == null) { fail("the Esc › Mods scan of the copies did not finish in 120 s"); yield break; }
            for (int f = 0; f < 10; f++) yield return null;   // the primers_scanned handler and a few frames of drawing
            Debug.Log(log + $"Esc › Mods scan: {scan.Scanned} saves in {scan.Milliseconds} ms ({scan.BytesRead} bytes); "
                + $"Primer Helper running={helper.Running} steps={helper.BudgetSteps} error='{helper.Error}'");
            if (scan.Scanned < _copies) { fail($"the scan saw {scan.Scanned} saves, wanted at least {_copies}"); yield break; }
            if (!rt.Host.Find(ModId).Running) { fail("Primer Helper stopped after the Esc › Mods scan: " + rt.Host.Find(ModId).Error); yield break; }
            ui.Pause.Resume();
            until = Now() + 5;
            while (Now() < until && ui.Pause.Blocking) yield return null;

            // b. the window's own "Scan all my saves" button (the sphere screen's window): the result is drawn, bounded
            string toggled = rt.Host.RunAction(ModId, "toggle-window");
            if (toggled != null) { fail("toggle-window: " + toggled); yield break; }
            until = Now() + 5;
            while (Now() < until && !rt.IsWindowShown(ModId, ModId)) yield return null;
            var win = rt.Window(ModId, ModId);
            if (win == null) { fail("the primer-helper window did not open for the copies"); yield break; }
            int scanIdx = FindButtonIndex(win, "Scan all my saves");
            if (scanIdx < 0) { fail("no scan button in the window: " + Rows(win)); yield break; }
            before = rt.TakeFinishedPrimerScan(true);
            rt.Host.Click(win, scanIdx);
            until = Now() + 120;
            while (Now() < until && ((scan = rt.TakeFinishedPrimerScan(true)) == null || ReferenceEquals(scan, before))) yield return null;
            if (ReferenceEquals(scan, before)) scan = null;
            if (scan == null) { fail("the window's scan of the copies did not finish in 120 s"); yield break; }
            for (int f = 0; f < 10; f++) yield return null;
            helper = rt.Host.Find(ModId);
            win = rt.Window(ModId, ModId);
            int listIdx = win == null ? -1 : FindItemIndex(win, ModItemKind.List);
            int rows = listIdx < 0 ? 0 : win.Items[listIdx].Rows.Count;
            string lastRow = rows > 0 ? win.Items[listIdx].Rows[rows - 1] : "";
            Debug.Log(log + $"window scan: {scan.Scanned} saves in {scan.Milliseconds} ms; Primer Helper running={helper.Running} "
                + $"steps={helper.BudgetSteps} rows={rows} last='{lastRow}'");
            if (!helper.Running) { fail("Primer Helper stopped after the window's scan: " + helper.Error); yield break; }
            if (rows == 0 || rows > 9 || !lastRow.StartsWith("... ", StringComparison.Ordinal))
            {
                fail($"the window's rows are not bounded ({rows} rows, last '{lastRow}'): {Rows(win)}");
                yield break;
            }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-05-many-window.png"));
            rt.Host.RunAction(ModId, "toggle-window");   // closed again for the rest of the check

            // c. Slow Poke's action loops: it is stopped for its budget, said plainly; then Esc › Mods › Logs
            var slow = rt.Host.Find(SlowId);
            if (slow == null || !slow.Running) { fail("the Slow Poke test mod is not running: " + slow?.Error); yield break; }
            for (int i = 0; i <= ModHost.WarmUpCalls && rt.Host.Find(SlowId).Running; i++)
            {
                rt.Host.RunAction(SlowId, "loop");
                yield return null;
            }
            slow = rt.Host.Find(SlowId);
            string toast = rt.Host.ToastWhole(SlowId);
            Debug.Log(log + $"Slow Poke running={slow.Running} error='{slow.Error}' toast='{toast}'");
            if (slow.Running || toast != "Slow Poke " + ModHost.TookTooLong) { fail($"Slow Poke was not stopped plainly: '{toast}'"); yield break; }
            ui.Pause.Open(host, game, false);
            until = Now() + 5;
            while (Now() < until && !ui.Pause.Blocking) yield return null;
            ui.Pause.SelectHome(PauseView.HomeRow.Mods);
            yield return null;
            var page = ui.Pause.ModsViewForTest;
            page.OpenLogs();
            yield return new WaitForSecondsRealtime(0.6f);
            var logs = page.LogsForTest;
            bool helperLine = false, slowError = false;
            for (int i = 0; i < logs.LineCount; i++)
            {
                string line = logs.LineText(i);
                if (line.Contains(" · Primer Helper · ")) helperLine = true;
                if (line.Contains(" · Slow Poke · ") && line.Contains("took too long") && logs.LineIsError(i)) slowError = true;
            }
            Debug.Log(log + $"Mods › Logs: {logs.LineCount} lines, last '{logs.LineText(logs.LineCount - 1)}'");
            if (!slowError) { fail("Mods › Logs has no Slow Poke error line"); yield break; }
            yield return CaptureShot(Path.Combine(_shotsDir, $"{_prefix}-06-logs.png"));
            ui.Pause.Resume();
            until = Now() + 5;
            while (Now() < until && ui.Pause.Blocking) yield return null;
            // the row turns it on again without a restart
            rt.Host.SetEnabled(SlowId, true);
            bool back = rt.Host.Find(SlowId)?.Running == true;
            _manyNote = $"{_copies} copies scanned from Esc › Mods and the window, Primer Helper running ({rows} rows); "
                + $"Slow Poke stopped plainly and back from its row: {back}; Logs {logs.LineCount} lines (Primer Helper line {helperLine})";
            if (!back) fail("Slow Poke did not come back from its row: " + rt.Host.Find(SlowId)?.Error);
        }

        private static string Best(PrimerScanResult scan)
        {
            var sb = new StringBuilder();
            foreach (int i in scan.Best)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(scan.Saves[i].Name).Append(" (").Append(scan.Saves[i].Count).Append(')');
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        private static string Rows(ModWindow w)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < w.Count; i++)
            {
                if (w.Items[i].Kind == ModItemKind.Space) continue;
                sb.Append('[').Append(w.Items[i].Text);
                foreach (var r in w.Items[i].Rows) sb.Append(" / ").Append(r);
                sb.Append(']');
            }
            return sb.ToString();
        }

        private bool Clickable(ModRuntime rt, ModWindow win, int index)
        {
            if (!rt.ScreenPoint(win, index, 0, out Vector2 at)) return false;
            string picked = rt.PickedAt(at);
            Debug.Log("ffx selftest primer-helper: " + $"button '{win.Items[index].Text}' at {at}: picked '{picked}'");
            return picked.Contains("Button", StringComparison.Ordinal) && picked.Contains("mod-windows", StringComparison.Ordinal);
        }

        /// <summary>The game's packed save with another primer word, as a good file of the book's own folder.</summary>
        private static void WriteSave(bool classic, int slot, byte[] packed, uint bits)
        {
            byte[] bytes = (byte[])packed.Clone();
            for (int i = 0; i < 4; i++) bytes[Primers.Offset + i] = (byte)(bits >> (8 * i));
            Array.Clear(bytes, 0x64f4, 4);
            ushort crc = SaveLibrary.Crc(bytes, 0x40, 0x64b8);
            bytes[0x1a] = (byte)crc; bytes[0x1b] = (byte)(crc >> 8);
            bytes[0x64f4] = (byte)crc; bytes[0x64f5] = (byte)(crc >> 8);
            string dir = classic
                ? Path.Combine(Paths.Data, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X")
                : Path.Combine(Paths.Data, "anywhere");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "ffx_" + slot.ToString("D3", CultureInfo.InvariantCulture)), bytes);
        }

        private static int FindItemIndex(ModWindow w, ModItemKind kind)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Kind == kind) return i;
            return -1;
        }

        private static int FindItemById(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        private static int FindItemByIdPrefix(ModWindow w, string prefix, params string[] except)
        {
            for (int i = 0; i < w.Count; i++)
                if (w.Items[i].Id.StartsWith(prefix, StringComparison.Ordinal) && Array.IndexOf(except, w.Items[i].Id) < 0)
                    return i;
            return -1;
        }

        private static int FindButtonIndex(ModWindow w, string prefix)
        {
            for (int i = 0; i < w.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text.StartsWith(prefix, StringComparison.Ordinal))
                    return i;
            return -1;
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
                Debug.Log("ffx selftest primer-helper: " + $"picture {path} ({tex.width}x{tex.height})");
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
            Debug.Log($"ffx selftest primer-helper: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
