// FFXU (lane B291, capture-helper): live self-check for mod API 13 and the bundled capture-helper Lua mod.
// Lane B412: --capture-kill attacks once and checks the CAPTURED float word (mod API 32) against the arena's counts.
// Lane B452: the word must also name the capture (CAPTURED n/10, n the row's new count).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-capture-helper=capture|no-capture --devsave=N --battle=F,G,N --mods --assume-focus
    /// [--give-capture=CHR[,CHR...]] [--capture-shots=DIR] [--capture-shot-tag=NAME] [--capture-cost=S]
    /// [--capture-kill [--capture-kill-all] [--capture-effect=ring|net] [--capture-clip=S]]</c>: isolates the bundled <c>capture-helper</c>
    /// mod (copied with <c>enabled = true</c>) and checks, in the battle asked for:
    /// <list type="bullet">
    /// <item><c>capture</c>: Capture is put on the weapons of <c>--give-capture</c> (default 0) before the battle (the
    /// native side allows it only in this check). The first three must read ready, and exactly the living enemies that
    /// are arena fiends under 10 captures must show a <c>cap&lt;index&gt;</c> label (picture <c>TAG.png</c>).</item>
    /// <item><c>no-capture</c>: no grant; the first three must read not ready and no label is shown.</item>
    /// <item><c>--capture-cost=S</c> (either mode): S seconds each of the mod off, on, off, on in the battle: the
    /// mods' own time and allocations, main-thread work minus waits, render thread and GPU (mean, p95, p99).</item>
    /// <item><c>--capture-kill</c> (either mode, lane B412): Supercharge on, then Confirm at each command window until
    /// a fiend dies. In <c>capture</c> exactly one CAPTURED word must start over the fiend that died (none dropped),
    /// it must read <c>CAPTURED n/10</c> with n its arena row's new count (lane B452), and that count must have gone
    /// up by one; in <c>no-capture</c> no word may start and no count may move.
    /// Stills <c>TAG-captured-1..4.png</c> over the word; with boss-bars, <c>TAG-overkill-1..2.png</c> and the
    /// OVERKILL float in the log. <see cref="CaptureKill"/>.
    /// With <c>--capture-kill-all</c> (lane B478) it fights on until every fiend is dead and the battle has ended, then
    /// taps Confirm through the results as a player would: the word over the battle's last fiend must play whole over the
    /// battle's end (live to the end of its hold, on screen a second at least, at full alpha), stills
    /// <c>TAG-last-1..4.png</c> over it and <c>TAG-last-end.png</c>, <c>TAG-last-end2.png</c> after the battle.</item>
    /// </list>
    /// </summary>
    internal sealed class CaptureHelperSelfTest : MonoBehaviour
    {
        private const string ModId = "capture-helper";
        /// <summary>Lane B535 (review B506): the Arena window mod that took over capture-helper's region list.</summary>
        private const string ArenaId = "arena-helper";
        private const string BossBarsId = "boss-bars";
        private const string EncountersId = "encounters";

        private string _mode = "";
        private string _folder = "", _bundled = "", _stores = "", _shots = "", _shotTag = "";
        private int _costSeconds, _clipSeconds;
        private bool _withBossBars, _withEncounters, _fieldShot, _forceClassic;
        /// <summary>Lane B412: attack once after the badge checks and check the CAPTURED word.</summary>
        private bool _doKill;
        /// <summary>Lane B478: <c>--capture-kill-all</c>, fight to the battle's end and check the last fiend's word.</summary>
        private bool _killAll;
        /// <summary><c>--capture-effect</c>: <c>ring</c>, <c>net</c> or empty (the setting stays as it is).</summary>
        private string _effect = "";
        /// <summary>What <see cref="CaptureKill"/> found, for the PASS line.</summary>
        private string _killLine = "";
        private bool _started, _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-capture-helper") is not { Length: > 0 } mode) return;
            var test = new GameObject("Capture helper check").AddComponent<CaptureHelperSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-capture-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-capture-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-capture-stores");
            string shotsArg = GameSettings.Arg("capture-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "capture-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._shotTag = GameSettings.Arg("capture-shot-tag") ?? "";
            test._costSeconds = GameSettings.Int("capture-cost", 0);
            var cmdArgs = Environment.GetCommandLineArgs();
            test._withBossBars = GameSettings.HasFlag(cmdArgs, "capture-with-boss-bars");
            test._withEncounters = GameSettings.HasFlag(cmdArgs, "capture-with-encounters");
            test._fieldShot = GameSettings.HasFlag(cmdArgs, "capture-field-shot");
            test._forceClassic = GameSettings.HasFlag(cmdArgs, "capture-classic");
            test._doKill = GameSettings.HasFlag(cmdArgs, "capture-kill");
            test._killAll = GameSettings.HasFlag(cmdArgs, "capture-kill-all");
            test._doKill |= test._killAll;
            test._effect = (GameSettings.Arg("capture-effect") ?? "").Trim().ToLowerInvariant();
            if (test._effect.Length > 0 && test._effect != "ring" && test._effect != "net")
            {
                test.Finish(false, $"unknown --capture-effect '{test._effect}' (use ring or net)");
                return;
            }
            test._clipSeconds = GameSettings.Int("capture-clip", 0);
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the capture-helper mod folder: " + e.Message);
                return;
            }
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
            foreach (var sub in Directory.GetDirectories(src))
                CopyDir(sub, Path.Combine(dst, Path.GetFileName(sub)));
        }

        private void CopyBundledEnabled(string id, bool requireDisabled)
        {
            string src = Path.Combine(Application.streamingAssetsPath, "mods", id);
            if (!Directory.Exists(src)) throw new IOException($"missing bundled mod folder {src}");
            string dst = Path.Combine(_bundled, id);
            CopyDir(src, dst);
            string toml = Path.Combine(dst, "mod.toml");
            if (File.Exists(toml))
            {
                string text = File.ReadAllText(toml);
                if (requireDisabled && !text.Contains("enabled = false"))
                    throw new IOException($"the bundled {id}'s mod.toml lacks 'enabled = false'");
                if (text.Contains("enabled = false"))
                    File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
            }
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            CopyBundledEnabled(ModId, requireDisabled: true);
            // Lane B535: the region legs below drive the arena-helper window (B506), not capture-helper's old one
            if (_mode == "region" || _mode == "region-hidden") CopyBundledEnabled(ArenaId, requireDisabled: true);
            if (_withBossBars) CopyBundledEnabled(BossBarsId, requireDisabled: false);
            if (_withEncounters) CopyBundledEnabled(EncountersId, requireDisabled: false);
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        /// <summary>
        /// Lane B535 (review B506): the Arena window's Regions tab in the field. The setting is written as
        /// Settings \u203a Mods writes it; the window must open with the room's region picked and unfolded (its
        /// fiends listed with no click), go when the setting is turned off and come back with the same pick, and
        /// the mods must stay event-driven. The capture-helper leg it replaces died with region.lua (B506).
        /// </summary>
        private IEnumerator Region(ModRuntime mods, GameHost host)
        {
            string tag = string.IsNullOrEmpty(_shotTag) ? "region" : _shotTag;
            if (!mods.Host.SetModSettingValue(ArenaId, "window", true))
            { Finish(false, "arena-helper has no 'window' setting to turn on"); yield break; }
            Debug.Log($"ffx selftest capture-helper: arena window setting on ({mods.Host.FormatModSetting(ArenaId, "window")})");
            double since = -1, waited = Time.realtimeSinceStartupAsDouble;
            ModWindow window = null;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - waited > 150) { Finish(false, "the arena window never came in the field: " + Describe(mods)); yield break; }
                window = mods.Window(ArenaId, "arena");
                bool field = host.View.Current is { } fs && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0;
                if (window != null && window.Items.Count > 0 && field) { if (since < 0) since = now; if (now - since > 1.5) break; }
                else since = -1;
                yield return null;
            }
            var rows = new List<string>();
            for (int i = 0; i < window.Items.Count; i++) rows.Add(window.Items[i].Kind + ":" + window.Items[i].Text + " " + window.Items[i].Value);
            string listed = string.Join(", ", rows);
            Debug.Log($"ffx selftest capture-helper: arena window '{window.Title}' in map {host.View.Current?.World.Map}: {listed}; "
                + $"draggable {window.Draggable}, shown windows {mods.WindowsShown}");
            yield return Shot(tag);
            // Lane B535: the room's region opens picked and unfolded — captured fiends with no click, the old
            // capture-helper region window's job. The picked card is the first cards item's Selected (1-based).
            ModItem cards = null;
            foreach (var it in window.Items) if (it.Kind == ModItemKind.Cards) { cards = it; break; }
            if (cards == null || cards.Selected != 1)
            { Finish(false, $"the arena window opened with no region picked (cards selected={(cards == null ? "none" : cards.Selected.ToString())})"); yield break; }
            bool unfolded = false;
            foreach (var it in window.Items) if (it.Kind == ModItemKind.Row) { unfolded = true; break; }
            if (!unfolded) { Finish(false, "the arena window opened folded: the room's fiends need a click"); yield break; }
            // Review B535: unfolded in the item list is not enough — the heading and fiend rows must be on
            // screen in the window as drawn (at 220 the list filled the window and the fiends sat below the
            // fold, invisible with no click: the lead's still). The heading is the first Text item after the
            // cards; every fiend row after it must sit inside the window's bounds.
            int heading = -1, rowTotal = 0;
            for (int i = 0; i < window.Items.Count; i++)
                if (window.Items[i].Kind == ModItemKind.Text && heading < 0) heading = i;
                else if (window.Items[i].Kind == ModItemKind.Row) rowTotal++;
            if (heading < 0 || mods.VisibleRows(window, heading) == 0)
            { Finish(false, "the arena window opened unfolded but its fiend heading is below the window's fold"); yield break; }
            int shownRows = 0;
            for (int i = heading + 1; i < window.Items.Count; i++)
                if (window.Items[i].Kind == ModItemKind.Row) shownRows += mods.VisibleRows(window, i) > 0 ? 1 : 0;
            Debug.Log($"ffx selftest capture-helper: arena window fold check: {shownRows} of {rowTotal} fiend row(s) inside the drawn window");
            if (rowTotal == 0 || shownRows < rowTotal)
            { Finish(false, $"the arena window opened unfolded but only {shownRows} of {rowTotal} fiend row(s) show inside the drawn window (the rest below the fold)"); yield break; }
            // The setting off: the window goes; on again: the same items are back
            if (!mods.Host.SetModSettingValue(ArenaId, "window", false)) { Finish(false, "the arena window setting could not be turned off"); yield break; }
            for (int i = 0; i < 30; i++) yield return null;
            if (mods.Window(ArenaId, "arena") != null) { Finish(false, "with its setting off the arena window is still open"); yield break; }
            if (!mods.Host.SetModSettingValue(ArenaId, "window", true)) { Finish(false, "the arena window setting could not be turned on again"); yield break; }
            ModWindow again = null;
            for (int i = 0; i < 30 && again == null; i++) { again = mods.Window(ArenaId, "arena"); yield return null; }
            if (again == null || again.Items.Count != rows.Count)
            { Finish(false, $"the arena window did not come back with its setting on: {(again == null ? "closed" : again.Items.Count + " row(s)")}"); yield break; }
            for (int i = 0; i < rows.Count; i++)
            {
                string item = again.Items[i].Kind + ":" + again.Items[i].Text + " " + again.Items[i].Value;
                if (item != rows[i])
                { Finish(false, $"item {i} changed when the window came back: '{rows[i]}' then '{item}'"); yield break; }
            }
            if (mods.Host.Handles(ModEvent.Update) || mods.Host.Handles(ModEvent.Frame))
            { Finish(false, "a capture mod holds an update or frame handler with the arena window on"); yield break; }
            Finish(true, $"region: the arena window '{window.Title}' opened on the room's region in map {host.View.Current?.World.Map} "
                + $"({listed}); it went with its setting off and came back with the same items; no update or frame handler");
        }

        /// <summary>Lane B535: in a room with no encounter field the arena window's Regions tab picks nothing,
        /// and the region settles known with no rows. The still shows the room with the window's absence.</summary>
        private IEnumerator RegionHidden(ModRuntime mods, GameHost host)
        {
            string tag = string.IsNullOrEmpty(_shotTag) ? "region-hidden" : _shotTag;
            if (!mods.Host.SetModSettingValue(ArenaId, "window", true))
            { Finish(false, "arena-helper has no 'window' setting to turn on"); yield break; }
            Debug.Log($"ffx selftest capture-helper: region-hidden: arena window setting on ({mods.Host.FormatModSetting(ArenaId, "window")})");
            double waited = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var w = host.View.Current;
                bool field = w is { } fs && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0;
                if (field)
                {
                    var s = mods.State;
                    if (s.ArenaRegionKnown) break;
                    if (now - waited > 30) { Finish(false, "the region never settled known in the field: " + Describe(mods)); yield break; }
                }
                else waited = now;
                yield return null;
            }
            var s2 = mods.State;
            var window = mods.Window(ArenaId, "arena");
            Debug.Log($"ffx selftest capture-helper: region-hidden in map {host.View.Current?.World.Map}: jump={s2.ArenaJumpMap} "
                + $"known={s2.ArenaRegionKnown} area={s2.ArenaRegionArea} rows={s2.ArenaRegionRows.Count} window={(window == null ? "closed" : window.Items.Count + " row(s)")}");
            yield return Shot(tag);
            if (s2.ArenaRegionRows.Count != 0) { Finish(false, $"rows in a room with no encounter field: {s2.ArenaRegionRows.Count}"); yield break; }
            // Lane B535: the Arena window itself may open (its setting is on), but with no room region it
            // picks nothing and unfolds nothing — a town's fiend list is never claimed to be "here".
            if (window != null)
            {
                ModItem cards = null;
                bool unfolded = false;
                foreach (var it in window.Items)
                {
                    if (it.Kind == ModItemKind.Cards) cards = it;
                    if (it.Kind == ModItemKind.Row) unfolded = true;
                }
                if (cards == null || cards.Selected != 0 || unfolded)
                    { Finish(false, "the arena window picked or unfolded a region in a room with no encounter field"); yield break; }
            }
            Finish(true, $"region-hidden: map {host.View.Current?.World.Map} settled known with jump={s2.ArenaJumpMap}, area 0 and no rows; "
                + "the arena window opened with its setting on but picked and unfolded nothing");
        }

        private static bool HasCaptureRow(ModWindow w, int arenaId, int index)
        {
            if (w == null) return false;
            string id = arenaId >= 0 ? "a" + arenaId : "i" + index;
            for (int i = 0; i < w.Count; i++)
                if (string.Equals(w.Items[i].Id, id, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string Describe(ModRuntime mods)
        {
            var s = mods.State;
            var cap = mods.Window(ModId, "capture");
            var enemies = new List<string>();
            foreach (var b in s.Battlers)
                if (b.Enemy)
                    enemies.Add($"#{b.Index}(arena={b.ArenaId},captures={b.Captures},dead={b.Dead},row={(HasCaptureRow(cap, b.ArenaId, b.Index) ? "yes" : "no")})");
            // Lane B535: the region numbers (event map, jump map, area and rows) beside the battle numbers
            return $"battle={s.Battle} known={s.ArenaKnown} ready={s.CaptureReady} members=[{string.Join(",", s.CaptureMembers)}] "
                + $"weapons=[{string.Join(",", s.CaptureWeapons)}] enemies=[{string.Join(", ", enemies)}] shown={mods.WindowsShown} "
                + $"region: map={s.Map} jump={s.ArenaJumpMap} known={s.ArenaRegionKnown} area={s.ArenaRegionArea} rows=[{string.Join(",", s.ArenaRegionRows)}] names=[{string.Join(",", s.ArenaRegionNames)}]";
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 6; i++) yield return null;
            Debug.Log($"ffx selftest capture-helper: picture {name}: {file}");
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            if (_mode != "capture" && _mode != "no-capture" && _mode != "region" && _mode != "region-hidden") { Finish(false, $"unknown mode '{_mode}' (use capture, no-capture, region or region-hidden)"); yield break; }
            if (_forceClassic) FFXU.Runtime.Looks.LiveLook.Set(true, "selftest-capture-helper");

            ModRuntime mods = null;
            double modWait = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - modWait > 15) { Finish(false, $"capture-helper never loaded (loader on: {mods?.On})"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, "capture-helper failed: " + mod.Error); yield break; }
            Debug.Log("ffx selftest capture-helper: mod loaded and running");
            // Lane B535: the arena window's region legs (B506's mod); no battle
            if (_mode == "region-hidden") { yield return RegionHidden(mods, host); yield break; }
            if (_mode == "region") { yield return Region(mods, host); yield break; }
            if (_effect.Length > 0)
            {
                // The choice is the player's setting: written as Settings › Mods writes it, before any word can play
                if (!mods.Host.SetModSettingValue(ModId, "effect", _effect))
                { Finish(false, $"capture-helper has no 'effect' setting to set to {_effect}"); yield break; }
                Debug.Log($"ffx selftest capture-helper: captured effect set to {_effect} ({mods.Host.FormatModSetting(ModId, "effect")})");
            }

            if (GameSettings.Arg("battle") is not { Length: > 0 } battleArg) { Finish(false, "--battle=F,G,N is needed"); yield break; }
            string[] parts = battleArg.Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, $"bad --battle={battleArg}"); yield break; }

            double readySince = -1, fieldWait = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - fieldWait > 120) { Finish(false, "the field never gave control: " + Describe(mods)); yield break; }
                if (host.View.Current is { } fs && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0)
                {
                    if (readySince < 0) readySince = now;
                    if (now - readySince > 1.2) break;
                }
                else readySince = -1;
                yield return null;
            }
            // Outside battle the first three are the front line; no capture weapon on any developer save.
            Debug.Log("ffx selftest capture-helper: field: " + Describe(mods));
            if (FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } missing) { Finish(false, missing); yield break; }
            if (!mods.State.ArenaKnown) { Finish(false, "the arena list was not read in the field: " + Describe(mods)); yield break; }
            if (_fieldShot)
            {
                for (int i = 0; i < 15; i++) yield return null;
                yield return Shot((string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag) + "-field");
            }

            if (_mode == "capture")
            {
                // A kill must count from whichever member strikes first, so --capture-kill arms every member
                // (developer save 7's front line is Tidus and Lulu, 0 and 4)
                var chrs = new List<byte>();
                foreach (var c in (GameSettings.Arg("give-capture") ?? (_doKill ? "0,1,2,3,4,5,6" : "0")).Split(','))
                {
                    if (!byte.TryParse(c.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte chr) || chr > 17)
                    { Finish(false, $"--give-capture: '{c}' is not a character 0-17"); yield break; }
                    chrs.Add(chr);
                }
                if (!host.Game.SelfCheckGiveCapture(chrs.ToArray()))
                {
                    string why = FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } m ? m : host.Game.LastError;
                    Finish(false, "Capture refused: " + why);
                    yield break;
                }
            }
            if (!host.Game.RequestBattle(f, g, n)) { Finish(false, $"RequestBattle({f},{g},{n}) refused: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffx selftest capture-helper: requested battle {f},{g},{n}");

            double battleStart = Time.realtimeSinceStartupAsDouble;
            while (!(host.View.Current is { } s && s.World.Battle && BattleData.Shared.View.InBattle && s.Menus.BattleWindow != 0))
            {
                if (Time.realtimeSinceStartupAsDouble - battleStart > 60 || Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "the battle never reached its command window: " + Describe(mods)); yield break; }
                yield return null;
            }
            for (int i = 0; i < 20; i++) yield return null;
            foreach (var line in RequestAnswers.Take(host.Game.RequestResults)) Debug.Log("ffx selftest capture-helper: native: " + line);
            Debug.Log("ffx selftest capture-helper: battle ready: " + Describe(mods));

            if (!_withBossBars && !_withEncounters && (mods.Host.Handles(ModEvent.Update) || mods.Host.Handles(ModEvent.Frame)))
            { Finish(false, "capture-helper still holds an update or frame handler"); yield break; }

            bool wantReady = _mode == "capture";
            if (mods.State.CaptureReady != wantReady)
            { Finish(false, $"expected ready={wantReady}: " + Describe(mods)); yield break; }
            int enemies = 0, labels = 0, arena = 0;
            foreach (var b in mods.State.Battlers)
            {
                if (!b.Enemy) continue;
                enemies++;
                if (b.ArenaId >= 0) arena++;
                bool want = wantReady && !b.Dead && b.ArenaId >= 0 && b.Captures < FFXU.Interop.FfxGame.CaptureMax;
                bool has = mods.Host.Badges.Find(ModId, b.Index, "capture") != null;
                if (want != has) { Finish(false, $"enemy #{b.Index}: capture badge {(has ? "shown" : "missing")}: " + Describe(mods)); yield break; }
                if (has) labels++;
            }
            if (enemies == 0) { Finish(false, "no enemies in the battle"); yield break; }
            if (wantReady && labels == 0) { Finish(false, "no capture badge shown (no arena fiend under 10 in this battle?): " + Describe(mods)); yield break; }
            if (!wantReady && mods.Host.Badges.CountForMod(ModId) != 0) { Finish(false, "capture badge shown without a capture weapon: " + Describe(mods)); yield break; }
            yield return Shot(string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag);

            if (_doKill)
            {
                yield return CaptureKill(host, mods, wantReady, deadline);
                if (_finish) yield break;
            }

            var costLines = new List<string>();
            if (_costSeconds > 0)
            {
                yield return MeasureCost(mods, Math.Max(2, _costSeconds), wantReady, costLines);
                if (_finish) yield break;
            }
            Finish(true, $"{_mode} ok ({enemies} enemies, {arena} arena fiends, {labels} labels): {Describe(mods)}"
                + (_killLine.Length > 0 ? " | " + _killLine : "")
                + (costLines.Count > 0 ? " | cost " + string.Join(" | ", costLines) : ""));
        }

        // ---- lane B412: one attack, the CAPTURED word and the arena's count -----------------------------------------

        private const int F2Supercharge = 0x3c, ConfirmKey = 0x1c;
        /// <summary>The mod's word: it starts to condense at 0.12 s, its seal lands at 0.34 s, it holds to 1.36 s and is gone at 2.11 s.</summary>
        private const float WordGoneSec = 2.11f;
        /// <summary>Stills over the word, each this many seconds after it started (lane B412's two styles look their part in each).</summary>
        private static readonly float[] WordStillAges = { 0.15f, 0.36f, 0.80f, 1.70f };
        private static readonly string[] WordStillNames =
        {
            "the ring or the net closing in over the fiend; the word is only beginning to show",
            "the seal landed with its bloom; the word nearly settled",
            "the word held over the fiend's middle, the ring's ripple out and its motes rising",
            "the word rising away and fading",
        };
        /// <summary>Stills over an OVERKILL (with boss-bars), each this many seconds after it was first seen.</summary>
        private static readonly float[] OverkillStillAges = { 0.30f, 2.0f };
        private static readonly string[] OverkillStillNames = { "OVERKILL at its peak, with the CAPTURED word over the fiend", "OVERKILL burning away" };

        private static int ArenaSum(ModState s)
        {
            int sum = 0;
            foreach (int c in s.ArenaCaptures) sum += c;
            return sum;
        }

        /// <summary>The arena rows whose count moved since <paramref name="before"/> (lane B412's evidence that the game counted a capture).</summary>
        private static string ArenaChanges(int[] before, ModState s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < before.Length && i < s.ArenaCaptures.Length; i++)
            {
                if (before[i] == s.ArenaCaptures[i]) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("row ").Append(i).Append(": ").Append(before[i]).Append(" -> ").Append(s.ArenaCaptures[i]);
            }
            return sb.Length > 0 ? sb.ToString() : "no count moved";
        }

        /// <summary>
        /// Of the enemies alive when the check began (<paramref name="atStart"/>), those no longer alive now are added to
        /// <paramref name="died"/>, each named in <paramref name="why"/>: read dead, gone from the list, or (how the game
        /// shows a fiend as it dies, measured live on developer save 7: still listed and not yet dead) off the arena's list.
        /// </summary>
        private static void NoteDied(ModState s, IReadOnlyCollection<int> atStart, HashSet<int> died, StringBuilder why)
        {
            foreach (int idx in atStart)
            {
                if (died.Contains(idx)) continue;
                ModBattler b = default;
                bool listed = false;
                foreach (var x in s.Battlers) if (x.Index == idx) { b = x; listed = true; break; }
                string how = !listed ? "gone from the list" : b.Dead ? "read dead" : b.ArenaId < 0 ? "still listed as alive, but off the arena's list" : null;
                if (how == null) continue;
                died.Add(idx);
                if (why.Length > 0) why.Append("; ");
                why.Append("battler ").Append(idx).Append(' ').Append(how);
            }
        }

        private static string Secs(double since, double now) => since >= 0 ? (now - since).ToString("F3", CultureInfo.InvariantCulture) + " s" : "?";

        /// <summary>Whether battler <paramref name="idx"/> is listed as drawn on screen now (false when it is gone from the list).</summary>
        private static bool Drawn(ModState s, int idx)
        {
            foreach (var x in s.Battlers) if (x.Index == idx) return x.OnScreen;
            return false;
        }

        /// <summary>The frame of a clip whose time is nearest to <paramref name="t"/> (-1 when the clip is empty).</summary>
        private static int NearestFrame(IList<double> times, double t)
        {
            int best = -1;
            double bestGap = double.PositiveInfinity;
            for (int k = 0; k < times.Count; k++)
            {
                double gap = Math.Abs(times[k] - t);
                if (gap < bestGap) { bestGap = gap; best = k; }
            }
            return best;
        }

        /// <summary>A clip frame (JPEG, at most 1280 px wide) as the still's PNG.</summary>
        private void JpegToPng(string source, string target)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(source))) throw new IOException("could not read " + source);
                File.WriteAllBytes(target, tex.EncodeToPNG());
            }
            finally { Destroy(tex); }
        }

        /// <summary>One CAPTURED word as this check watched it, frame by frame (lane B478).</summary>
        private sealed class SeenWord
        {
            public int Battler;
            public string Text;
            /// <summary>The frame it was first seen live (real time), and the word's start on the view's clock.</summary>
            public double FirstAt, Start;
            /// <summary>The last frame it was seen live (real time), its age then, the most alpha and the seconds it was drawn.</summary>
            public double LastAt = -1, LastAge, MaxAlpha, DrawnSec;
            /// <summary>Lane B478: still live once the battle had ended.</summary>
            public bool LiveAfterBattle;
        }

        /// <summary>The word holds to here (<see cref="HudFloatWordAnim.HoldEnd"/> for the mod's 0.9 s duration).</summary>
        private const float WordHoldSec = 1.36f;
        /// <summary>Lane B478: the word over the battle's last fiend must be on screen at least this long.</summary>
        private const float LastWordDrawnSec = 1.0f;

        private static SeenWord WordOver(List<SeenWord> words, int battler)
        {
            foreach (var w in words) if (w.Battler == battler) return w;
            return null;
        }

        private string WordLine(SeenWord w, double since)
        {
            if (w == null) return "none was seen";
            return $"'{w.Text}' over battler {w.Battler}: first seen {Secs(since, w.FirstAt)} after the last death was first seen, "
                + $"live to age {w.LastAge:F2} s (its hold ends at {WordHoldSec:F2} s), on screen {w.DrawnSec:F2} s, alpha at most {w.MaxAlpha:F2}, "
                + (w.LiveAfterBattle ? "still live after the battle ended" : "gone before the battle ended");
        }

        /// <summary>
        /// Lane B412 (either mode): Supercharge on, then Confirm at each command window until a fiend dies. Lane B478
        /// with <c>--capture-kill-all</c>: until every fiend that was alive at the start has died and the battle has
        /// ended, then Confirm through the results as a player would. It watches for the CAPTURED words and the arena's
        /// counts, and takes stills over the words (straight from the screen, or from the clip's frames with
        /// <c>--capture-clip</c>). A fiend counts as died when one of those alive at the start is read dead, gone from
        /// the list, or off the arena's list (see <see cref="NoteDied"/>). To pass, in <c>capture</c> exactly one word
        /// must start over each arena fiend that died (none dropped), each must read <c>CAPTURED n/10</c> with n its
        /// arena row's count after that capture (lane B452), and each row must have gone up by one a fiend of it; in
        /// <c>no-capture</c> no word may start and no count may move. With one attack (<c>--capture-kill</c> alone)
        /// exactly one fiend must have died. With <c>--capture-kill-all</c> the word over the battle's last fiend
        /// (lane B478) must also play whole over the battle's end: live to the end of its hold, on screen for a second
        /// at least, and at full alpha. What it found goes into <see cref="_killLine"/>.
        /// </summary>
        private IEnumerator CaptureKill(GameHost host, ModRuntime mods, bool capture, double deadline)
        {
            string tag = string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag;
            var state = mods.State;
            var arenaBefore = (int[])state.ArenaCaptures.Clone();
            int sumBefore = ArenaSum(state);
            var rowBefore = new Dictionary<int, (int Arena, int Captures)>();
            foreach (var b in state.Battlers)
                if (b.Enemy && !b.Dead) rowBefore[b.Index] = (b.ArenaId, b.Captures);
            int started0 = mods.FloatWordsStarted, dropped0 = mods.FloatWordsDropped;
            // Lane B478: --capture-kill-all fights on to the battle's end
            bool all = _killAll;
            Debug.Log($"ffx selftest capture-helper: kill{(all ? "-all" : "")}: {rowBefore.Count} enemies alive, arena count {sumBefore}, "
                + $"words started {started0}, dropped {dropped0}: {Describe(mods)}");
            if (rowBefore.Count == 0) { Finish(false, "no living enemy to attack: " + Describe(mods)); yield break; }
            var deadSet = new HashSet<int>();
            var deadOrder = new List<int>();

            // Supercharge (F2): the hit is 9,999, so one attack kills a fiend
            if (host.View.Current is { } s0 && !s0.Boosters.Powerup) host.Tap(F2Supercharge);
            double settle = Time.realtimeSinceStartupAsDouble + 0.3;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (host.View.Current is not { Boosters: { Powerup: true } })
            { Finish(false, "Supercharge (F2) did not switch on: " + Describe(mods)); yield break; }

            var clip = _clipSeconds > 0 ? new BossBarsSelfTest.FrameClip() : null;
            string clipDir = clip != null ? Path.Combine(_shots, tag + "-kill-clip") : null;
            Coroutine clipCo = clip != null ? StartCoroutine(clip.Record(clipDir, _clipSeconds)) : null;

            var stills = new List<string>();
            var words = new List<SeenWord>();
            var live = new List<ModHudView.HudFloatWordInfo>(8);
            bool sawOverkill = false, secondTap = false, done = false, battleEnded = false, fieldAgain = false, resultsTapped = false;
            bool endShot = false, endShot2 = false;
            double deadAt = -1, lastDeathAt = -1, overkillStart = -1, battleEndAt = -1, nextResultsTap = -1;
            int taps = 0, attacks = 0, wordStill = 0, overkillStill = 0, lastStill = 0, resultsTaps = 0;
            double nextTapAt = Time.realtimeSinceStartupAsDouble + 0.5;
            double end = Math.Min(deadline - 8.0, Time.realtimeSinceStartupAsDouble + Math.Max(all ? 90.0 : 40.0, _clipSeconds + 12.0));
            while (!done && Time.realtimeSinceStartupAsDouble < end)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var s = host.View.Current;
                var view = mods.HudView;
                double frameDt = Time.unscaledDeltaTime;

                // While the battle runs: a fiend that was alive at the start and is no longer (the list empties when it
                // ends, so the last one is still noticed in the frame the battle is over)
                if (!battleEnded)
                {
                    var diedNow = new StringBuilder();
                    NoteDied(mods.State, rowBefore.Keys, deadSet, diedNow);
                    if (diedNow.Length > 0)
                    {
                        lastDeathAt = now;
                        if (deadAt < 0) deadAt = now;
                        foreach (int idx in deadSet) if (!deadOrder.Contains(idx)) deadOrder.Add(idx);
                        Debug.Log($"ffx selftest capture-helper: kill: a fiend died: {diedNow}; {deadSet.Count} of {rowBefore.Count}; "
                            + $"arena {ArenaChanges(arenaBefore, state)}; words started {mods.FloatWordsStarted - started0}, dropped {mods.FloatWordsDropped - dropped0}");
                    }
                    if (!state.Battle)
                    {
                        battleEnded = true;
                        battleEndAt = now;
                        nextResultsTap = now + 1.0;
                        var alive = new StringBuilder();
                        foreach (var w in words)
                            if (w.LastAt == now) alive.Append($"; '{w.Text}' over battler {w.Battler} live at age {w.LastAge:F2} s");
                        Debug.Log($"ffx selftest capture-helper: kill: the battle ended: {deadSet.Count} of {rowBefore.Count} dead, "
                            + $"{Secs(lastDeathAt, now)} after the last death was first seen; words started {mods.FloatWordsStarted - started0}, "
                            + $"dropped {mods.FloatWordsDropped - dropped0}{alive}");
                    }
                }

                // The words, frame by frame
                live.Clear();
                view?.CopyLiveFloatWords(ModId, view.AnimNow, live);
                foreach (var info in live)
                {
                    var w = WordOver(words, info.Battler);
                    if (w == null)
                    {
                        w = new SeenWord { Battler = info.Battler, Text = info.Text, FirstAt = now, Start = view.AnimNow - info.Age };
                        words.Add(w);
                        view.CanvasSize(out float cw, out float ch);
                        // Lane B452: a fiend that died while one long frame ran is gone by now; its word is where it was last drawn
                        bool has = mods.TryGetBattlerPoints(info.Battler, cw, ch, out var pt);
                        string place = $"head=({pt.HeadX:F0},{pt.HeadY:F0}) centre=({pt.CentreX:F0},{pt.CentreY:F0}) reach={pt.Reach:F0} px depth={pt.Depth:F1}";
                        string where = !has ? "its fiend is no longer drawn"
                            : Drawn(state, info.Battler) ? place
                            : $"gone from the screen; where it was last drawn {mods.LastDrawnAgo(info.Battler):F2} s ago: {place}";
                        Debug.Log($"ffx selftest capture-helper: kill: word '{info.Text}' seen over battler {info.Battler} ({info.Style}), age {info.Age:F3} s, "
                            + $"alpha {info.Alpha:F2}, {(info.Drawn ? "drawn" : "not drawn")}: x={info.X:F0} y={info.Y:F0} reach={info.Reach:F0} px on the {cw:F0}x{ch:F0} canvas; "
                            + $"the battler now: {where}; {Secs(lastDeathAt, now)} after the last death was first seen; "
                            + $"{(battleEnded ? $"{Secs(battleEndAt, now)} after the battle ended" : "the battle still on")}");
                    }
                    w.LastAt = now;
                    w.LastAge = info.Age;
                    if (info.Alpha > w.MaxAlpha) w.MaxAlpha = info.Alpha;
                    if (info.Drawn) w.DrawnSec += frameDt;
                    if (battleEnded) w.LiveAfterBattle = true;
                }
                // The battle's last fiend is the one whose death left none standing (lane B478: in a longer battle the
                // first fiend to fall is not it, and its word is not the one these stills are of)
                var lastWord = all && deadSet.Count < rowBefore.Count ? null
                    : deadOrder.Count > 0 ? WordOver(words, deadOrder[deadOrder.Count - 1]) : null;

                // Stills straight from the screen while no clip runs (a clip takes the screen itself, at the end of each frame).
                // A word's age is read on the view's clock, the one its start is on: that clock stands still while the game
                // is paused, so against real time the stills came early and said a wrong alpha (lane B478's review)
                if (clip == null)
                {
                    if (all && lastWord != null && lastStill < WordStillAges.Length && view.AnimNow - lastWord.Start >= WordStillAges[lastStill])
                    {
                        string name = $"{tag}-last-{lastStill + 1}";
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
                        stills.Add($"{name}.png: {WordStillNames[lastStill]} (the battle's last fiend's word, age {view.AnimNow - lastWord.Start:F2} s; {WordPlace(mods, lastWord.Start, view.AnimNow)})");
                        lastStill++;
                    }
                    else if (!all && words.Count > 0 && wordStill < WordStillAges.Length && view.AnimNow - words[0].Start >= WordStillAges[wordStill])
                    {
                        string name = $"{tag}-captured-{wordStill + 1}";
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
                        string at = WordPlace(mods, words[0].Start, view.AnimNow);
                        stills.Add($"{name}.png: {WordStillNames[wordStill]} (word age {view.AnimNow - words[0].Start:F2} s; {at})");
                        wordStill++;
                    }
                    if (all && battleEnded && lastWord != null && lastWord.LastAt == now)
                    {
                        // Lane B478: the word over the battle's last fiend, still playing over what follows the battle
                        if (!endShot)
                        {
                            endShot = true;
                            string name = $"{tag}-last-end";
                            ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
                            stills.Add($"{name}.png: the battle has ended and the last fiend's word is still playing (word age {lastWord.LastAge:F2} s; {WordPlace(mods, lastWord.Start, view.AnimNow)})");
                        }
                        else if (!endShot2 && now >= battleEndAt + 0.6)
                        {
                            endShot2 = true;
                            string name = $"{tag}-last-end2";
                            ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
                            stills.Add($"{name}.png: {Secs(battleEndAt, now)} after the battle ended, the last fiend's word still playing (word age {lastWord.LastAge:F2} s; {WordPlace(mods, lastWord.Start, view.AnimNow)})");
                        }
                    }
                    if (sawOverkill && overkillStill < OverkillStillAges.Length && now - overkillStart >= OverkillStillAges[overkillStill])
                    {
                        string name = $"{tag}-overkill-{overkillStill + 1}";
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
                        stills.Add($"{name}.png: {OverkillStillNames[overkillStill]} ({now - overkillStart:F2} s after the OVERKILL float was first seen)");
                        overkillStill++;
                    }
                }
                if (!sawOverkill && _withBossBars && view != null && view.TryFindLiveFloat(BossBarsId, view.AnimNow, out var ov, ModHudFloatKind.Overkill))
                {
                    sawOverkill = true;
                    overkillStart = view.AnimNow;
                    Debug.Log($"ffx selftest capture-helper: kill: OVERKILL float seen (-{ov.Value}, style {ov.OverkillStyle}, scale {ov.BaseScale:F2}), "
                        + $"{Secs(deadAt, now)} after the first death was seen");
                }

                // The attack: Confirm picks Attack at the command window and its target after. An attack that misses is
                // simply tried again at the next command window; one that lands is left to finish. With one attack the
                // check stops at the first death; to the battle's end (lane B478) each death must first have had its word.
                int wordsForDead = 0;
                foreach (var w in words) if (deadSet.Contains(w.Battler)) wordsForDead++;
                bool wordSettled = !capture || wordsForDead >= deadSet.Count;
                bool mayAttack = !battleEnded && deadSet.Count < rowBefore.Count && wordSettled
                    && (deadSet.Count == 0 || now - lastDeathAt >= (all ? 1.2 : 0.0))
                    && s != null && s.World.Battle && s.Menus.BattleWindow != 0 && now >= nextTapAt;
                if (mayAttack && SelfTestInput.TapIfIdle(host, ConfirmKey, 2))
                {
                    if (!secondTap) attacks++;
                    Debug.Log($"ffx selftest capture-helper: kill: confirm {taps + 1} ({(secondTap ? "the target" : "Attack")}) on battle window {s.Menus.BattleWindow}, battler {s.Menus.BattleCharacter}");
                    taps++;
                    nextTapAt = now + (secondTap ? 4.0 : 0.35);
                    secondTap = !secondTap;
                }

                // Lane B478: after the battle, Confirm through the results as a player would
                if (all && battleEnded && now >= nextResultsTap && SelfTestInput.TapIfIdle(host, ConfirmKey, 2))
                {
                    resultsTapped = true;
                    resultsTaps++;
                    nextResultsTap = now + 1.0;
                    Debug.Log($"ffx selftest capture-helper: kill: confirm {resultsTaps} after the battle ended ({Secs(battleEndAt, now)} after), on window {s?.Menus.BattleWindow ?? 0}");
                }
                if (all && battleEnded && s != null && s.World.PlayerControl && !s.World.MapChange && !s.World.Battle && s.Messages.Count == 0) fieldAgain = true;

                // Done: with one attack, once the word has played out, or 3 s after a death that brought no word; to the
                // battle's end, once the results are through and every word has gone (3.5 s at least, 8 s at most)
                if (all)
                {
                    bool anyLive = false;
                    foreach (var w in words) if (w.LastAt == now) anyLive = true;
                    double sinceEnd = battleEnded ? now - battleEndAt : -1;
                    done = battleEnded && sinceEnd >= 3.5 && (!anyLive || sinceEnd >= 8.0) && (resultsTapped || fieldAgain || sinceEnd >= 6.0);
                }
                else
                    done = words.Count > 0 ? now - words[0].FirstAt >= WordGoneSec + 0.5 : deadSet.Count > 0 && now - deadAt >= 3.0;
                yield return null;
            }

            double wordStart = words.Count > 0 ? words[0].Start : -1;
            var finalLast = deadOrder.Count > 0 ? WordOver(words, deadOrder[deadOrder.Count - 1]) : null;
            if (clipCo != null)
            {
                yield return clipCo;
                Debug.Log($"ffx selftest capture-helper: kill: clip {clipDir} frames={clip.Kept} median={clip.Median:F1}ms p95={clip.P95:F1}ms");
                // When each frame was taken, and how old the word and the OVERKILL float were in it
                var csv = new StringBuilder("frame,time,word_age,overkill_age\n");
                for (int k = 0; k < clip.Times.Count; k++)
                {
                    csv.Append(k).Append(',').Append(clip.Times[k].ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                        .Append(wordStart >= 0 ? (clip.Times[k] - wordStart).ToString("F4", CultureInfo.InvariantCulture) : "").Append(',')
                        .Append(overkillStart >= 0 ? (clip.Times[k] - overkillStart).ToString("F4", CultureInfo.InvariantCulture) : "").Append('\n');
                }
                File.WriteAllText(Path.Combine(clipDir, "frames.csv"), csv.ToString());
                for (int i = 0; i < WordStillAges.Length; i++)
                {
                    int k = NearestFrame(clip.Times, wordStart + WordStillAges[i]);
                    if (wordStart < 0 || k < 0) continue;
                    string name = all ? $"{tag}-last-{i + 1}" : $"{tag}-captured-{i + 1}";
                    JpegToPng(Path.Combine(clipDir, $"{k:0000}.jpg"), Path.Combine(_shots, name + ".png"));
                    stills.Add($"{name}.png (clip frame {k:0000}): {WordStillNames[i]} (word age {clip.Times[k] - wordStart:F2} s; {WordPlace(mods, wordStart, clip.Times[k])})");
                }
                for (int i = 0; i < OverkillStillAges.Length; i++)
                {
                    int k = NearestFrame(clip.Times, overkillStart + OverkillStillAges[i]);
                    if (!sawOverkill || k < 0) continue;
                    string name = $"{tag}-overkill-{i + 1}";
                    JpegToPng(Path.Combine(clipDir, $"{k:0000}.jpg"), Path.Combine(_shots, name + ".png"));
                    stills.Add($"{name}.png (clip frame {k:0000}): {OverkillStillNames[i]} ({clip.Times[k] - overkillStart:F2} s after the OVERKILL float was first seen)");
                }
            }
            else if (stills.Count > 0)
            {
                // The screenshots are written after their frames: give them time before the run quits
                double written = Time.realtimeSinceStartupAsDouble + 1.5;
                while (Time.realtimeSinceStartupAsDouble < written) yield return null;
            }

            int started = mods.FloatWordsStarted - started0, dropped = mods.FloatWordsDropped - dropped0;
            int deadCount = deadSet.Count;
            string deadText = string.Join(", ", deadOrder);
            string arena = ArenaChanges(arenaBefore, state);
            _killLine = $"kill{(all ? "-all" : "")}: {deadCount} dead ({deadText}); CAPTURED words started {started}, dropped {dropped}, seen {words.Count}; arena {arena}"
                + (all ? $"; the battle {(battleEnded ? $"ended {Secs(lastDeathAt, battleEndAt)} after the last death was first seen" : "had not ended")}; last word {WordLine(finalLast, lastDeathAt)}" : "")
                + (sawOverkill ? "; OVERKILL float seen" : "") + $"; {attacks} attack(s), {taps} confirms"
                + (all ? $", {resultsTaps} confirm(s) after the battle" : "");
            foreach (string still in stills) Debug.Log("ffx selftest capture-helper: picture " + still);

            if (!all)
            {
                var firstWord = words.Count > 0 ? words[0] : null;
                if (deadCount == 0)
                { Finish(false, $"no fiend died in {attacks} attack(s) ({taps} confirms): {_killLine}"); yield break; }
                if (deadCount != 1)
                { Finish(false, $"{deadCount} fiends died, not the one this check attacks: {_killLine}"); yield break; }
                int diedIndex = deadOrder[0];
                bool wasKnown = rowBefore.TryGetValue(diedIndex, out var was);
                int rowDelta = wasKnown && was.Arena >= 0 && was.Arena < arenaBefore.Length ? state.ArenaCaptures[was.Arena] - arenaBefore[was.Arena] : 0;
                int sumDelta = ArenaSum(state) - sumBefore;
                if (capture)
                {
                    if (started != 1)
                    { Finish(false, $"expected exactly one CAPTURED word over the captured fiend, got {started} started ({dropped} dropped): {_killLine}"); yield break; }
                    if (dropped != 0)
                    { Finish(false, $"a CAPTURED word was dropped: its fiend was not on screen when the word arrived: {_killLine}"); yield break; }
                    if (firstWord == null || firstWord.Battler != diedIndex)
                    { Finish(false, $"the CAPTURED word played over battler {firstWord?.Battler ?? -1}, but battler {diedIndex} died: {_killLine}"); yield break; }
                    if (!wasKnown || was.Arena < 0)
                    { Finish(false, $"the fiend that died (battler {diedIndex}) did not read as an arena fiend before it died, yet a word played: {_killLine}"); yield break; }
                    if (rowDelta != 1 || sumDelta != 1)
                    { Finish(false, $"the dead fiend's arena row {was.Arena} moved by {rowDelta} and the arena's counts by {sumDelta} in all, not by one: {_killLine}"); yield break; }
                    // Lane B452: the word names the capture, the row's count after it over the arena's maximum
                    string wantText = "CAPTURED " + state.ArenaCaptures[was.Arena] + "/" + FFXU.Interop.FfxGame.CaptureMax;
                    if (firstWord.Text != wantText)
                    { Finish(false, $"the word read '{firstWord.Text}', not '{wantText}': {_killLine}"); yield break; }
                }
                else
                {
                    if (started != 0 || dropped != 0)
                    { Finish(false, $"a CAPTURED word started without a Capture weapon: {_killLine}"); yield break; }
                    if (sumDelta != 0)
                    { Finish(false, $"the arena's counts moved without a Capture weapon: {_killLine}"); yield break; }
                }
            }
            else
            {
                int diedIndex = deadOrder.Count > 0 ? deadOrder[deadOrder.Count - 1] : -1;
                if (!battleEnded || deadCount != rowBefore.Count)
                { Finish(false, $"the battle did not end with every fiend dead: {deadCount} of {rowBefore.Count} died, the battle {(battleEnded ? "ended" : "was still on")}: {_killLine}"); yield break; }
                if (capture)
                {
                    int arenaDead = 0, sumDelta = ArenaSum(state) - sumBefore;
                    foreach (int idx in deadOrder)
                        if (rowBefore.TryGetValue(idx, out var was) && was.Arena >= 0 && was.Captures < FFXU.Interop.FfxGame.CaptureMax) arenaDead++;
                    if (started != arenaDead || dropped != 0)
                    { Finish(false, $"expected exactly one CAPTURED word over each of the {arenaDead} arena fiends that died, got {started} started ({dropped} dropped): {_killLine}"); yield break; }
                    if (sumDelta != arenaDead)
                    { Finish(false, $"the arena's counts moved by {sumDelta} for {arenaDead} arena fiends that died: {_killLine}"); yield break; }
                    // Lane B452: each word names its capture, its row's count after it: a row's words count up from its first count
                    foreach (var (row, first) in RowsOfDead(rowBefore, deadOrder))
                    {
                        int k = 0;
                        foreach (int idx in deadOrder)
                        {
                            if (!rowBefore.TryGetValue(idx, out var was) || was.Arena != row) continue;
                            var w = WordOver(words, idx);
                            string wantText = "CAPTURED " + (first + k + 1) + "/" + FFXU.Interop.FfxGame.CaptureMax;
                            if (w == null || w.Text != wantText)
                            { Finish(false, $"the word over battler {idx} read '{w?.Text}', not '{wantText}' (row {row} counted {first} before the battle): {_killLine}"); yield break; }
                            k++;
                        }
                        if (k > 0 && state.ArenaCaptures[row] != first + k)
                        { Finish(false, $"arena row {row} reads {state.ArenaCaptures[row]} after {k} word(s) over it from {first}: {_killLine}"); yield break; }
                    }
                    // Lane B478: the word over the battle's last fiend plays whole, over the battle's end
                    if (finalLast == null)
                    { Finish(false, $"no CAPTURED word was seen over the battle's last fiend (battler {diedIndex}): {_killLine}"); yield break; }
                    if (finalLast.LastAge < HudFloatWordAnim.TotalSec(0.9f) - 0.1f)
                    { Finish(false, $"the word over the battle's last fiend was cut {HudFloatWordAnim.TotalSec(0.9f) - finalLast.LastAge:F2} s before the end of its time (the battle's end took it) (it lasted {finalLast.LastAge:F2} s; {Secs(finalLast.FirstAt, battleEndAt)} from its start to the battle's end): {_killLine}"); yield break; }
                    if (finalLast.DrawnSec < LastWordDrawnSec)
                    { Finish(false, $"the word over the battle's last fiend was on screen for only {finalLast.DrawnSec:F2} s: {_killLine}"); yield break; }
                    if (finalLast.MaxAlpha < 0.9f)
                    { Finish(false, $"the word over the battle's last fiend never showed at full strength (alpha at most {finalLast.MaxAlpha:F2}): {_killLine}"); yield break; }
                }
                else
                {
                    int sumDelta = ArenaSum(state) - sumBefore;
                    if (started != 0 || dropped != 0)
                    { Finish(false, $"a CAPTURED word started without a Capture weapon: {_killLine}"); yield break; }
                    if (sumDelta != 0)
                    { Finish(false, $"the arena's counts moved without a Capture weapon: {_killLine}"); yield break; }
                }
            }
            Debug.Log("ffx selftest capture-helper: kill ok: " + _killLine);
        }

        /// <summary>Lane B478: the arena rows of the fiends that died, each with its count before the battle.</summary>
        private static List<(int Row, int First)> RowsOfDead(Dictionary<int, (int Arena, int Captures)> rowBefore, List<int> deadOrder)
        {
            var rows = new List<(int, int)>();
            foreach (int idx in deadOrder)
            {
                if (!rowBefore.TryGetValue(idx, out var was) || was.Arena < 0) continue;
                bool known = false;
                foreach (var r in rows) if (r.Item1 == was.Arena) known = true;
                if (!known) rows.Add((was.Arena, was.Captures));
            }
            return rows;
        }

        /// <summary>Where the word is at <paramref name="t"/> (canvas pixels, alpha, rise): what a still of that moment holds.</summary>
        /// <summary>Where the word is on the view's clock at <paramref name="t"/> (the clock its start is on), or that it is no longer live.</summary>
        private static string WordPlace(ModRuntime mods, double wordStart, double t)
        {
            var view = mods.HudView;
            if (view == null || !view.TryGetLiveFloatWord(ModId, -1, t, out var w)) return "the word is no longer live";
            HudFloatWordAnim.Word((float)(t - wordStart), 0.9f, out float alpha, out float scale, out _, out _, out float rise);
            return $"word at x={w.X:F0} y={w.Y:F0} reach={w.Reach:F0} px, alpha {alpha:F2}, scale {scale:F2}, rise {rise:F2}";
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, bool labels, List<string> lines)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            try
            {
                // Only this mod goes off and on (the loader and the other mods keep running): the difference is its own.
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    mods.Host.SetEnabled(ModId, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    bool running = mods.Host.Find(ModId) is { Running: true };
                    if (on != running) { Finish(false, $"cost {name}: capture-helper running={running}"); yield break; }
                    if (on && labels && mods.Host.Badges.CountForMod(ModId) == 0) { Finish(false, $"cost {name}: no badge shown: {Describe(mods)}"); yield break; }
                    var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var modMs = new List<double>(8192); var modBytes = new List<double>(8192);
                    var gcBytes = new List<double>(8192);
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double gg = Ms(gpu);
                        if (gg > 0) gpuMs.Add(gg);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gcKnown)
                        {
                            long gcNow = AllocCounter.TotalBytes();
                            if (gcNow >= gcLast) { gcBytes.Add(gcNow - gcLast); gcLast = gcNow; }
                            else gcKnown = false;
                        }
                    }
                    string line = $"{name} (frames {gap.Count}, labels {mods.WindowsShown}): mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    lines.Add(line);
                    Debug.Log("ffx selftest capture-helper: cost " + line);
                }
            }
            finally
            {
                mods.Host.SetEnabled(ModId, true);
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }

        private static string Stat(List<double> values, string unit)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, CultureInfo.InvariantCulture)}";
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-capture-helper: {why})";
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
