// FFXU (review of lane blitz-scorers-cheat): live check of mod API 25 and the bundled blitz-scorers-editor mod on a
// post-Luca developer save: both competitions read on the field, one saved goal set and read back through the cheat
// ticket, the mod's own +1 button on Esc › Mods (refused with cheats off, paid with them on), then restored.
using System;
using System.Collections;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-blitz-scorers-editor --devsave=82 --mods --assume-focus [--scorers-editor-shots=DIR]</c>: copies the
    /// bundled <c>blitz-scorers-editor</c> switched on into the run's own bundled folder, then in the field reads
    /// <c>ffxu_blitz_competition_scorers</c> for auto, league and tournament; sets the top league scorer's saved goals
    /// to +7 through <c>ffxu_set_blitz_goals</c> and reads them back; opens Esc › Mods › Blitz Scorers Editor (pictures
    /// <c>01-mods-table</c>, <c>02-refused</c>, <c>03-plus-one</c>), presses the top row's +1 with "Allow cheat mods"
    /// off (refused, unchanged) and on (one more), and writes the first value back.
    /// </summary>
    internal sealed class BlitzScorersEditorSelfTest : MonoBehaviour
    {
        private const string ModId = "blitz-scorers-editor";
        private string _bundled = "", _shots = "";
        private bool _done;
        private readonly SelfTestInput _input = new SelfTestInput("FFXU virtual blitz-scorers-editor keyboard");
        private readonly byte[] _buf = new byte[BlitzScorers.WireBytes];
        private readonly BlitzScorers _sc = new BlitzScorers();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-blitz-scorers-editor") && GameSettings.Arg("selftest-blitz-scorers-editor") == null)
                return;
            var test = new GameObject("Blitz scorers editor check").AddComponent<BlitzScorersEditorSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._bundled = Path.Combine(Paths.Data, "selftest-blitz-scorers-editor-bundled");
            string shots = GameSettings.Arg("scorers-editor-shots");
            test._shots = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "blitz-scorers-editor-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            try { test.Prepare(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the bundled mod copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = Path.Combine(Paths.Data, "selftest-blitz-scorers-editor-mods");
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-blitz-scorers-editor-stores");
        }

        private void Prepare()
        {
            string mods = Path.Combine(Paths.Data, "selftest-blitz-scorers-editor-mods");
            string stores = Path.Combine(Paths.Data, "selftest-blitz-scorers-editor-stores");
            foreach (var dir in new[] { _bundled, mods, stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(mods);
            Directory.CreateDirectory(_shots);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
            string toml = Path.Combine(dst, "mod.toml");
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false")) throw new IOException(ModId + "/mod.toml lacks 'enabled = false'");
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
        }

        private void Start() => StartCoroutine(Run());

        private static void Log(string s) => Debug.Log("ffx selftest blitz-scorers-editor: " + s);

        private string Describe(FfxGame game, byte comp)
        {
            int n = game.BlitzCompetitionScorers(comp, _buf);
            if (n < BlitzScorers.WireBytes || !_sc.Decode(_buf, n) || !_sc.Active) return $"comp {comp}: none (n={n})";
            var sb = new System.Text.StringBuilder();
            sb.Append($"comp {comp}: competition {_sc.Competition} round {_sc.Round} flags 0x{_sc.Flags:x2} rows {_sc.Count}:");
            for (int i = 0; i < _sc.Count; i++)
            {
                var r = _sc.Rows[i];
                sb.Append($" [{r.Rank}. #{r.Player} team {r.Team} {r.Goals}g live {r.MatchGoals}]");
            }
            return sb.ToString();
        }

        /// <summary>Player <paramref name="player"/>'s goals in <paramref name="comp"/>'s table now, -1 if not listed.</summary>
        private int GoalsOf(FfxGame game, byte comp, int player)
        {
            int n = game.BlitzCompetitionScorers(comp, _buf);
            if (n < BlitzScorers.WireBytes || !_sc.Decode(_buf, n) || !_sc.Active) return -1;
            for (int i = 0; i < _sc.Count; i++) if (_sc.Rows[i].Player == player) return _sc.Rows[i].Goals;
            return -1;
        }

        private IEnumerator SetAndWait(FfxGame game, uint comp, uint player, uint goals, Action<string> done)
        {
            long ticket = game.SetBlitzGoals(comp, player, goals);
            if (ticket <= 0) { done("refused at once: " + game.LastError); yield break; }
            double until = Time.realtimeSinceStartupAsDouble + 5;
            string json = "";
            while (Time.realtimeSinceStartupAsDouble < until && game.SetBlitzGoalsResult(ticket, out json) == FfxGame.GrantState.Pending)
                yield return null;
            done(json);
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = true;
            GameHost host = null;
            Ui ui = null;
            ModRuntime mods = null;
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no field control"); yield break; }
                host = GameHost.Instance;
                ui = Ui.Instance;
                mods = ModRuntime.Instance;
                bool ready = host is { Started: true } && ui != null && ui.Pause.Warm && mods is { On: true }
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
                    && !s.World.MapLoading && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu;
                if (ready) { if (since < 0) since = now; if (now - since > 1.0) break; }
                else since = -1;
                yield return null;
            }
            var game = host.Game;
            var mod = mods.Host.Find(ModId);
            if (mod is not { Running: true } || mod.Manifest.Api != 25)
            { Finish(false, $"{ModId} not running as API 25 (error {mod?.Error})"); yield break; }
            var w = host.View.Current.World;
            Log($"field: map {w.Map}, story {w.Story}, {Screen.width}x{Screen.height}");

            // 1. both competitions on the field
            string auto = Describe(game, FfxGame.BlitzCompAuto);
            string league = Describe(game, FfxGame.BlitzCompLeague);
            string cup = Describe(game, FfxGame.BlitzCompTournament);
            Log("read " + auto);
            Log("read " + league);
            Log("read " + cup);
            if (game.BlitzCompetitionScorers(9, _buf) != 0) { Finish(false, "comp 9 was not refused"); yield break; }
            if (game.BlitzCompetitionScorers(FfxGame.BlitzCompLeague, new byte[8]) != 0) { Finish(false, "a short buffer was not refused"); yield break; }

            // pick a league player: the top scorer when one exists, else Tidus (player 0), who is listed once he scores
            byte comp = FfxGame.BlitzCompLeague;
            int n0 = game.BlitzCompetitionScorers(comp, _buf);
            bool listed = n0 >= BlitzScorers.WireBytes && _sc.Decode(_buf, n0) && _sc.Active && _sc.Count > 0;
            int player = listed ? _sc.Rows[0].Player : 0;
            int before = listed ? _sc.Rows[0].Goals - _sc.Rows[0].MatchGoals : 0;
            Log($"target: league player #{player}, saved goals {before} (listed {listed})");

            // 2. one write and its read-back
            string json = null;
            uint want = (uint)(before + 7);
            yield return SetAndWait(game, comp, (uint)player, want, j => json = j);
            Log("set_blitz_goals → " + json);
            if (json == null || !json.Contains("\"ok\":true") || !json.Contains($"\"goals_after\":{want}"))
            { Finish(false, "the write did not answer ok: " + json); yield break; }
            int after = GoalsOf(game, comp, player);
            Log($"read back: player #{player} league goals {after}");
            if (after != (int)want) { Finish(false, $"read back {after}, wanted {want}"); yield break; }

            // bad requests refused at once
            if (game.SetBlitzGoals(1, 60, 1) != 0 || game.SetBlitzGoals(3, 0, 1) != 0 || game.SetBlitzGoals(1, 0, 10000) != 0)
            { Finish(false, "an out-of-range request was queued"); yield break; }

            // 3. Esc › Mods › Blitz Scorers Editor
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open the menu"); yield break; }
            for (int i = 0; i < 12 && ui.Pause.Cursor != (int)PauseView.HomeRow.Mods; i++) yield return _input.Tap(Key.UpArrow);
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            if (ui.Pause.Screen != "Mods") { Finish(false, "the Mods page did not open: " + ui.Pause.Screen); yield break; }
            var page = ui.Pause.ModsViewForTest;
            yield return null;
            if (page.Current != ModActionsView.Level.Actions)
            {
                int idx = -1;
                for (int i = 0; i < page.RowCount; i++) if (page.RowText(i).Contains("Blitz Scorers Editor")) { idx = i; break; }
                if (idx < 0) { Finish(false, "no Blitz Scorers Editor row on the Mods page"); yield break; }
                page.Select(idx, true);
                yield return null;
            }
            yield return WaitFrames(10);
            int row = -1;
            var rows = new System.Text.StringBuilder();
            for (int i = 0; i < page.RowCount; i++)
            {
                string t = page.RowText(i);
                rows.Append(" | ").Append(t);
                if (row < 0 && t.StartsWith("1. ", StringComparison.Ordinal)) row = i;
            }
            Log($"mod page '{page.Title}' rows:{rows}");
            yield return Shot("01-mods-table");
            if (row < 0) { Finish(false, "the table has no first scorer row"); yield break; }

            // 4. +1 with cheats off: refused, unchanged
            int top = TopPlayer(game, comp);
            int topGoals = GoalsOf(game, comp, top);
            UserSettings.Current.AllowCheatMods = false;
            int toasts0 = mods.Toasts.Count;
            if (!page.ClickButtonForTest(row, 1)) { Finish(false, "the +1 button did not click"); yield break; }
            yield return WaitSeconds(0.8);
            string refusal = mods.Toasts.Count > toasts0 ? mods.Toasts[mods.Toasts.Count - 1] : "";
            Log($"cheats off: toast '{refusal}', goals {GoalsOf(game, comp, top)} (were {topGoals})");
            if (GoalsOf(game, comp, top) != topGoals || !refusal.Contains(ModHost.CheatsOffToast))
            { Finish(false, "the cheats-off press was not refused cleanly"); yield break; }
            yield return Shot("02-refused");

            // 5. +1 with cheats on: one more, the table rebuilt
            UserSettings.Current.AllowCheatMods = true;
            toasts0 = mods.Toasts.Count;
            if (!page.ClickButtonForTest(row, 1)) { Finish(false, "the +1 button did not click"); yield break; }
            double end = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < end && GoalsOf(game, comp, top) == topGoals) yield return null;
            yield return WaitFrames(10);
            string paid = mods.Toasts.Count > toasts0 ? mods.Toasts[mods.Toasts.Count - 1] : "";
            int topAfter = GoalsOf(game, comp, top);
            string row0 = page.RowCount > row ? page.RowText(row) : "";
            Log($"cheats on: toast '{paid}', goals {topGoals} -> {topAfter}, row now '{row0}'");
            if (topAfter != topGoals + 1) { Finish(false, $"+1 gave {topAfter}, wanted {topGoals + 1}"); yield break; }
            yield return Shot("03-plus-one");

            // 6. restore the developer save's own value (the run's save is never written)
            yield return CloseMenu(ui);
            json = null;
            yield return SetAndWait(game, comp, (uint)player, (uint)before, j => json = j);
            Log("restored → " + json);
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"league #{player} {before} -> {want} read back; +1 via the mod refused off, paid on; restored");
        }

        private int TopPlayer(FfxGame game, byte comp)
        {
            int n = game.BlitzCompetitionScorers(comp, _buf);
            return n >= BlitzScorers.WireBytes && _sc.Decode(_buf, n) && _sc.Count > 0 ? _sc.Rows[0].Player : -1;
        }

        private IEnumerator CloseMenu(Ui ui)
        {
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);
        }

        private IEnumerator Shot(string name)
        {
            yield return WaitFrames(3);
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            if (File.Exists(file)) File.Delete(file); // an old picture is not this run's
            ScreenCapture.CaptureScreenshot(file);
            yield return WaitFrames(4);
            Log($"picture {name}: {file}");
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static IEnumerator WaitSeconds(double s)
        {
            double end = Time.realtimeSinceStartupAsDouble + s;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-blitz-scorers-editor: {why})";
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
