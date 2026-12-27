// FFXU (lane B134, enemy-editor): automated live self-tests for file mods (--selftest-file-mod-hp)
// and the Enemies & Formations editor window (--selftest-enemy-editor).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The <c>ffxu-editor</c> mod a check may write and delete. Revert Whole Mod removes that folder with everything in
    /// it, and in the player's mods folder, or the one <c>--mods-dir</c> names, it can hold someone's edits. So a check
    /// starts only where there is none, or one it marked as its own.
    /// </summary>
    internal static class SelfTestEditorMod
    {
        private const string Mark = "made-by-selftest.txt";
        internal static string Folder => Path.Combine(FileModDiscovery.ResolveModsFolder(GameSettings.Arg), "ffxu-editor");

        /// <summary>Why a check must leave <paramref name="folder"/> alone, or null.</summary>
        internal static string? NotOurs(string folder) => Directory.Exists(folder) && !File.Exists(Path.Combine(folder, Mark))
            ? $"{folder} is there already and this check would delete it: pass a --data-dir or --mods-dir without one" : null;

        internal static void Claim(string folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Mark), "A self-test made this mod and may delete it.\n");
        }
    }

    /// <summary>
    /// Two player self-tests for lane B134:
    /// <list type="bullet">
    /// <item><c>--selftest-file-mod-hp --devsave=7 --battle=3,0,0 [--expect-enemy-hp=N] [--mods --mods-dir=PATH | --no-mods]</c>:
    /// starts the battle, logs all enemy MaxHPs from <c>Snapshot.Battlers</c>, and asserts <c>--expect-enemy-hp</c> when given.</item>
    /// <item><c>--selftest-enemy-editor --devsave=7 --assume-focus --mute [--enemy-editor-shots=DIR]</c>:
    /// verifies the ~ launcher opens Enemies editor, captures pictures of monster list + record + 3D model preview,
    /// formations tab, and edited record with original beside edited value; saves an HP edit to <c>ffxu-editor</c>,
    /// fights battle <c>8,0,0</c> (Besaid Beach, current map of devsave 7) via "Fight it" and proves the live enemy
    /// HP changed; wins the battle, deletes the mod via Revert Whole Mod, fights <c>8,0,0</c> again and proves the
    /// enemy HP is back to original.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1114)]
    internal sealed class EnemyEditorSelfTest : MonoBehaviour
    {
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-file-mod-hp") || GameSettings.Flag("selftest-enemy-editor"))
                new GameObject("Enemy editor self-test").AddComponent<EnemyEditorSelfTest>();
        }

        private void Start()
        {
            if (GameSettings.Flag("selftest-file-mod-hp")) StartCoroutine(RunFileModHp());
            else if (GameSettings.Flag("selftest-enemy-editor")) StartCoroutine(RunEditorFlow());
        }

        private void OnDestroy() => _input.Dispose();

        private static void Say(string msg) => Debug.Log("ffx selftest enemy-editor: " + msg);

        private void Finish(bool pass, string reason)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log(pass ? $"ffx selftest enemy-editor: PASS ({reason})" : $"ffx selftest enemy-editor: FAIL ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private static bool FieldReady()
        {
            if (GameHost.Instance is not { Started: true } host || host.StartupPackPending) return false;
            if (host.View.Current is not { } s) return false;
            if (Ui.Instance is not { Pause: { Warm: true } }) return false;
            if (s.World.MapChange || !s.World.PlayerControl || s.World.Battle || s.Menus.MainMask != 0 || s.Menus.EscMenu || s.Menus.BattleEnd.Open) return false;
            if (string.IsNullOrEmpty(s.World.Level) || !s.World.Level.StartsWith("/map/", StringComparison.Ordinal)) return false;
            return StateView3D.Instance is { LoadHolding: false } sv && sv.MapLevel == s.World.Level;
        }

        private static bool TryGetEnemies(out List<(int Index, int Hp, int MaxHp)> enemies)
        {
            enemies = new List<(int, int, int)>();
            if (GameHost.Instance?.View.Current is not { } s || !s.World.Battle) return false;
            foreach (var b in s.Battlers)
                if (b.Index >= 20 && b.MaxHp > 0)
                    enemies.Add((b.Index, b.Hp, b.MaxHp));
            return enemies.Count > 0;
        }

        private static bool ParseBattle(string arg, out int field, out int group, out int form)
        {
            field = group = form = 0;
            var parts = arg.Split(',');
            return parts.Length == 3
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out field)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out group)
                && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out form);
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (string.IsNullOrEmpty(dir)) yield break;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name);
            for (int i = 0; i < 8; i++) yield return null;
            if (File.Exists(file)) File.Delete(file);
            ScreenCapture.CaptureScreenshot(file);
            double t0 = Time.realtimeSinceStartupAsDouble;
            long lastLen = -1;
            while (Time.realtimeSinceStartupAsDouble - t0 < 5.0)
            {
                yield return null;
                if (File.Exists(file))
                {
                    long len = new FileInfo(file).Length;
                    if (len > 0 && len == lastLen) break;
                    lastLen = len;
                }
            }
            if (File.Exists(file)) Say($"shot {name} ({new FileInfo(file).Length} bytes)");
            else Say($"shot {name} MISSING");
        }

        private IEnumerator RunFileModHp()
        {
            string battleArg = GameSettings.Arg("battle") ?? "3,0,0";
            if (!ParseBattle(battleArg, out int bf, out int bg, out int bfm))
            { Finish(false, $"invalid --battle={battleArg}"); yield break; }

            int expectHp = GameSettings.Int("expect-enemy-hp", -1);
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (!FieldReady() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!FieldReady()) { Finish(false, "timed out waiting for field ready"); yield break; }

            var host = GameHost.Instance!;
            if (!host.Game!.RequestBattle(bf, bg, bfm))
            { Finish(false, "RequestBattle failed: " + host.Game.LastError); yield break; }

            List<(int Index, int Hp, int MaxHp)> enemies = new List<(int, int, int)>();
            double bDeadline = Time.realtimeSinceStartupAsDouble + 30.0;
            while (Time.realtimeSinceStartupAsDouble < bDeadline)
            {
                if (TryGetEnemies(out enemies)) break;
                yield return null;
            }
            if (enemies.Count == 0) { Finish(false, "timed out waiting for battle enemies"); yield break; }

            var parts = new List<string>(enemies.Count);
            bool matched = expectHp < 0;
            foreach (var e in enemies)
            {
                parts.Add($"#{e.Index}={e.Hp}/{e.MaxHp}");
                if (e.MaxHp == expectHp) matched = true;
            }
            string summary = string.Join(", ", parts);
            Say($"battle {bf},{bg},{bfm} enemies: {summary}");
            if (!matched) { Finish(false, $"expected an enemy with MaxHp={expectHp}, saw {summary}"); yield break; }
            Finish(true, $"enemies {summary}");
        }

        private IEnumerator RunEditorFlow()
        {
            string? shotsDir = GameSettings.Arg("enemy-editor-shots") is { Length: > 0 } rel
                ? Path.Combine(Paths.Data, rel) : null;
            if (SelfTestEditorMod.NotOurs(SelfTestEditorMod.Folder) is { } theirs) { Finish(false, theirs); yield break; }

            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (!FieldReady() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!FieldReady()) { Finish(false, "timed out waiting for field ready"); yield break; }

            var host = GameHost.Instance!;
            // 1. Measure closed-window frame work (60 frames)
            using (var mainRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 128))
            {
                var mainMs = new List<double>(60);
                for (int i = 0; i < 60; i++)
                {
                    yield return null;
                    if (mainRec.Valid && mainRec.LastValue > 0) mainMs.Add(mainRec.LastValue / 1e6);
                }
                if (mainMs.Count > 0)
                {
                    mainMs.Sort();
                    double mean = 0;
                    for (int i = 0; i < mainMs.Count; i++) mean += mainMs[i];
                    mean /= mainMs.Count;
                    double p95 = mainMs[Math.Min(mainMs.Count - 1, (int)(mainMs.Count * 0.95))];
                    Say($"closed-window main-thread frame work: mean={mean:F2}ms p95={p95:F2}ms (n={mainMs.Count})");
                }
            }

            // 2. Open Debug Launcher via ~ and choose "enemy-editor"
            yield return _input.Tap(Key.Backquote);
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (!DebugLauncher.Open && Time.realtimeSinceStartupAsDouble - t0 < 5.0) yield return null;
            if (!DebugLauncher.Open) { Finish(false, "DebugLauncher did not open on ~"); yield break; }
            if (!DebugLauncher.Instance!.Choose("enemy-editor")) { Finish(false, "enemy-editor entry missing from DebugLauncher"); yield break; }

            t0 = Time.realtimeSinceStartupAsDouble;
            while ((!EnemyEditorView.Open || EnemyEditorView.Instance?.IsLoading == true) && Time.realtimeSinceStartupAsDouble - t0 < 15.0) yield return null;
            var ed = EnemyEditorView.Instance;
            if (ed == null || !ed.IsOpen || ed.IsLoading) { Finish(false, "EnemyEditorView did not finish opening"); yield break; }
            Say($"enemy-editor open: {(ed.LastOpenCold ? "cold" : "warm")} open {ed.LastOpenMs:F1} ms + apply {ed.LastApplyMs:F1} ms main thread ({ed.LastLoadTotalMs:F1} ms total)");
            if (ed.State.Monsters.Count < 300) { Finish(false, $"expected >= 300 monsters, got {ed.State.Monsters.Count}"); yield break; }
            if (ed.State.Fields.Count < 20) { Finish(false, $"expected >= 20 battle fields, got {ed.State.Fields.Count}"); yield break; }

            // 3. Inspect field 8 (bsil05_00 — Besaid Beach, devsave 7's current map) to pick its first monster
            const int testField = 8;
            ed.SetModeForTest(formations: true);
            ed.SelectFieldById(testField);
            for (int i = 0; i < 6; i++) yield return null;
            var field = ed.State.CurrentField;
            if (field == null || field.Groups.Count == 0 || field.Groups[0].Formations.Count == 0)
            { Finish(false, $"field {testField} formation data missing"); yield break; }

            // Screenshot: Formations & Encounters tab
            yield return Shot(shotsDir, "03-formations.png");

            int targetMonsterId = 1;
            foreach (var slot in field.Groups[0].Formations[0].Monsters)
            {
                if (slot.Id.HasValue && slot.Id.Value >= 0x1000)
                {
                    targetMonsterId = slot.Id.Value & 0x0fff;
                    break;
                }
            }
            Say($"battle {testField},0,0 first monster: m{targetMonsterId:000}");

            // 4. Switch to Enemies tab, select that monster, wait for 3D preview to draw
            ed.SetModeForTest(formations: false);
            ed.SelectMonsterById(targetMonsterId);
            t0 = Time.realtimeSinceStartupAsDouble;
            while (!ed.PreviewReady && Time.realtimeSinceStartupAsDouble - t0 < 8.0) yield return null;
            bool previewWasReady = ed.PreviewReady;
            Say($"monster m{targetMonsterId:000} previewReady={previewWasReady}");

            // Screenshot: Monster list + original record + turning 3D model preview
            yield return Shot(shotsDir, "01-monster-record.png");

            var rec = ed.State.CurrentMonster;
            if (rec == null) { Finish(false, "CurrentMonster is null"); yield break; }
            long origHp = rec.GetOriginalLong("stats.hp");
            long newHp = origHp + 555;
            rec.SetDraft("stats.hp", newHp);
            SelfTestEditorMod.Claim(SelfTestEditorMod.Folder);
            // Save writes <data>/mods/ffxu-editor/files/... and activates live overlay
            if (!ed.SaveCurrentMonster()) { Finish(false, "SaveCurrentMonster failed: " + ed.StatusText); yield break; }
            for (int i = 0; i < 6; i++) yield return null;

            // Screenshot: Saved edited record showing original value beside edited value
            yield return Shot(shotsDir, "02-monster-edited.png");

            string modToml = Path.Combine(FileModDiscovery.ResolveModsFolder(GameSettings.Arg), "ffxu-editor", "mod.toml");
            if (!File.Exists(modToml)) { Finish(false, "ffxu-editor/mod.toml was not created on save"); yield break; }

            // 5. Fight it (battle 8,0,0) and verify the edited HP appears in battle!
            if (!ed.FightBattle(testField, 0, 0, $"edited m{targetMonsterId:000}"))
            { Finish(false, "FightBattle (edited) failed: " + ed.StatusText); yield break; }

            List<(int Index, int Hp, int MaxHp)> enemies = new List<(int, int, int)>();
            t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 30.0)
            {
                if (TryGetEnemies(out enemies)) break;
                yield return null;
            }
            bool sawEdited = false;
            foreach (var e in enemies) if (e.MaxHp == newHp) sawEdited = true;
            Say($"battle after Save: enemies={enemies.Count}, sawEdited({newHp})={sawEdited}");
            if (!sawEdited)
            {
                string dump = string.Join(", ", enemies.ConvertAll(e => $"#{e.Index}={e.MaxHp}"));
                Finish(false, $"after Save, expected MaxHp={newHp} in battle {testField},0,0, saw: {dump}");
                yield break;
            }
            // Wait until the battle shatter finishes and the command window opens (battle status = active)
            // before capturing the screenshot and calling RequestBattleWin.
            double menuDeadline = Time.realtimeSinceStartupAsDouble + 15.0;
            while (Time.realtimeSinceStartupAsDouble < menuDeadline)
            {
                if (host.View.Current is { Menus: { BattleWindow: > 0 } }) break;
                yield return null;
            }
            for (int i = 0; i < 10; i++) yield return null;
            yield return Shot(shotsDir, "04-battle-edited.png");

            // 6. Win battle cleanly and confirm through the results screen (BattleEnd.Open stays true
            //    even after returning to the field until confirmed closed).
            if (!host.Game!.RequestBattleWin()) { Finish(false, "RequestBattleWin failed"); yield break; }
            double winSentAt = Time.realtimeSinceStartupAsDouble;
            double nextTapAt = winSentAt + 0.5;
            double winDeadline = winSentAt + 40.0;
            while (!FieldReady() && Time.realtimeSinceStartupAsDouble < winDeadline)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var cur = host.View.Current;
                if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winSentAt > 3.0)
                {
                    host.Game.RequestBattleWin();
                    winSentAt = now;
                }
                else if (cur != null && (cur.World.Battle || cur.Menus.BattleEnd.Open) && now >= nextTapAt)
                {
                    host.TapUpdates(0x1c, 2);
                    nextTapAt = now + 0.4;
                }
                yield return null;
            }
            if (!FieldReady()) { Finish(false, "timed out returning to field after battle win"); yield break; }

            ulong settledStart = host.View.Current?.Update ?? 0;
            double settleDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < settleDeadline)
            {
                var cur = host.View.Current;
                if (FieldReady() && cur != null && cur.Update >= settledStart + 20) break;
                yield return null;
            }

            // 7. Re-open editor on the field, Revert Whole Mod, verify folder deleted, Fight it again -> original HP restored!
            ed.Show(host);
            t0 = Time.realtimeSinceStartupAsDouble;
            while (ed.IsLoading && Time.realtimeSinceStartupAsDouble - t0 < 10.0) yield return null;
            Say($"enemy-editor reopen: {(ed.LastOpenCold ? "cold" : "warm")} open {ed.LastOpenMs:F1} ms + apply {ed.LastApplyMs:F1} ms main thread ({ed.LastLoadTotalMs:F1} ms total)");
            for (int i = 0; i < 4; i++) yield return null;
            if (!ed.RevertWholeMod()) { Finish(false, "RevertWholeMod failed: " + ed.StatusText); yield break; }
            if (File.Exists(modToml)) { Finish(false, "ffxu-editor/mod.toml still exists after RevertWholeMod"); yield break; }

            if (!ed.FightBattle(testField, 0, 0, $"reverted m{targetMonsterId:000}"))
            { Finish(false, "FightBattle (reverted) failed: " + ed.StatusText); yield break; }

            enemies.Clear();
            t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 30.0)
            {
                if (TryGetEnemies(out enemies)) break;
                yield return null;
            }
            bool sawOrig = false;
            foreach (var e in enemies) if (e.MaxHp == origHp) sawOrig = true;
            Say($"battle after RevertWholeMod: enemies={enemies.Count}, sawOrig({origHp})={sawOrig}");
            if (!sawOrig)
            {
                string dump = string.Join(", ", enemies.ConvertAll(e => $"#{e.Index}={e.MaxHp}"));
                Finish(false, $"after RevertWholeMod, expected MaxHp={origHp} in battle {testField},0,0, saw: {dump}");
                yield break;
            }

            Finish(true, $"m{targetMonsterId:000} HP {origHp} -> {newHp} (saved+Fight it) -> {origHp} (reverted+Fight it); previewReady={previewWasReady}");
        }
    }
}
