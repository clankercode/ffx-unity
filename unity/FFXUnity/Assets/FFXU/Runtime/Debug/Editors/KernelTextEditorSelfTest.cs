// FFXU (lane B138, kernel-text-editor): the live check of the Kernel tables and Text windows.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-kernel-text-editor=edit|revert|heal --devsave=7 [--mods-dir=DIR] [--kte-shots=DIR]</c>:
    /// <list type="bullet">
    /// <item><c>edit</c>: measures the frame's work with both windows closed, opens each from the <c>~</c> launcher
    /// twice (cold, then warm: main-thread ms logged), saves the Potion's power as <c>--kte-power</c> (default 10) and
    /// Keepa's Besaid Beach lines with a marker, reloads the save so the scene reads its messages again, talks to Keepa
    /// (worker 7) and checks the marker shows in the game's message window.</item>
    /// <item><c>revert</c>: Revert whole mod from the Text window, reloads, talks to Keepa again and checks the marker
    /// is gone and the Potion reads its archive power.</item>
    /// <item><c>heal</c> (beside <c>--selftest-battle-ui --battle=8,0,0 --battle-ui-walk --battle-ui-item</c>, with
    /// <c>--mods</c> so the editor mod is read at start): logs each heal number of the battle and, at the end, checks one reads
    /// <c>--kte-expect-heal</c>.</item>
    /// </list>
    /// Kernel tables are read once at the game's start, so the Potion edit shows in battle only in a later run; scene
    /// text is read at each load, so the Keepa edit shows in the same run.
    /// </summary>
    [DefaultExecutionOrder(1115)]
    internal sealed class KernelTextEditorSelfTest : MonoBehaviour
    {
        internal const string Marker = "[FFXU edit]";
        private const string Scene = "scene:bsil0000";
        private const int KeepaWorker = 7;
        private static readonly string[] KeepaLines = { "63", "64", "65", "66" };

        /// <summary>A virtual keyboard for <c>~</c>, made only by the modes that press it (in <c>heal</c> the battle
        /// check drives the game alone).</summary>
        private SelfTestInput? _keys;
        private SelfTestInput Keys => _keys ??= new SelfTestInput();
        private string _mode = "";
        private bool _finished;
        private int _expectHeal = -1;
        private string _heals = "";
        private bool _sawExpected;
        private int _lastUpdate = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-kernel-text-editor") is { Length: > 0 })
                new GameObject("Kernel/Text editor self-test").AddComponent<KernelTextEditorSelfTest>();
        }

        private void Start()
        {
            _mode = GameSettings.Arg("selftest-kernel-text-editor") ?? "";
            _expectHeal = GameSettings.Int("kte-expect-heal", -1);
            Say($"start mode={_mode} mods-dir={FileModDiscovery.ResolveModsFolder(GameSettings.Arg)}");
            if (_mode is "edit" or "revert" && SelfTestEditorMod.NotOurs(SelfTestEditorMod.Folder) is { } theirs) Finish(false, theirs);
            else if (_mode == "edit") StartCoroutine(RunEdit());
            else if (_mode == "revert") StartCoroutine(RunRevert());
            else if (_mode != "heal") Finish(false, $"unknown mode {_mode}");
        }

        private void OnDestroy() => _keys?.Dispose();

        private static void Say(string msg) => Debug.Log("ffx selftest kernel-text-editor: " + msg);

        private void Finish(bool pass, string reason)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log($"ffx selftest kernel-text-editor: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        // ---- heal: watch the battle's heal numbers ----------------------------------------------------------------

        private void LateUpdate()
        {
            if (_mode != "heal" || GameHost.Instance?.View.Current is not { } s || !s.World.Battle) return;
            if ((int)s.Update == _lastUpdate) return;
            _lastUpdate = (int)s.Update;
            foreach (var n in s.Effects.Numbers)
            {
                if (n.Colour != 1 || n.Age > 1 || n.Value <= 0) continue;
                string entry = n.Value.ToString(CultureInfo.InvariantCulture);
                Say($"heal number {n.Value} over battler {n.Battler} (update {s.Update})");
                _heals += (_heals.Length > 0 ? "," : "") + entry;
                if (n.Value == _expectHeal) _sawExpected = true;
            }
        }

        private void OnApplicationQuit()
        {
            if (_mode != "heal" || _finished) return;
            _finished = true;
            bool pass = _expectHeal < 0 ? _heals.Length > 0 : _sawExpected;
            Debug.Log($"ffx selftest kernel-text-editor: {(pass ? "PASS" : "FAIL")} (heal numbers [{_heals}], expected {_expectHeal})");
        }

        // ---- edit and revert ----------------------------------------------------------------------------------------

        private static bool FieldReady()
        {
            if (GameHost.Instance is not { Started: true } host || host.StartupPackPending) return false;
            if (host.View.Current is not { } s) return false;
            if (Ui.Instance is not { Pause: { Warm: true } }) return false;
            if (s.World.MapChange || !s.World.PlayerControl || s.World.Battle || s.World.Fading || s.Menus.MainMask != 0 || s.Menus.EscMenu) return false;
            if (string.IsNullOrEmpty(s.World.Level) || !s.World.Level.StartsWith("/map/", StringComparison.Ordinal)) return false;
            return StateView3D.Instance is { LoadHolding: false } sv && sv.MapLevel == s.World.Level;
        }

        private IEnumerator WaitField(double seconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!FieldReady() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
        }

        private string? ShotsDir => GameSettings.Arg("kte-shots") is { Length: > 0 } rel ? Path.Combine(Paths.Data, rel) : null;

        private IEnumerator Shot(string name)
        {
            if (ShotsDir is not { } dir) yield break;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name);
            for (int i = 0; i < 8; i++) yield return null;
            if (File.Exists(file)) File.Delete(file);
            ScreenCapture.CaptureScreenshot(file);
            double t0 = Time.realtimeSinceStartupAsDouble;
            long last = -1;
            while (Time.realtimeSinceStartupAsDouble - t0 < 5.0)
            {
                yield return null;
                if (!File.Exists(file)) continue;
                long len = new FileInfo(file).Length;
                if (len > 0 && len == last) break;
                last = len;
            }
            Say(File.Exists(file) ? $"shot {name} ({new FileInfo(file).Length} bytes)" : $"shot {name} MISSING");
        }

        /// <summary>The frame's work (RULES: main thread less its waits, render thread, GPU) over 120 frames.</summary>
        private IEnumerator MeasureWork(string what)
        {
            var sample = new ClickToMoveSelfTest.FrameWorkSample();
            using (var rec = new ClickToMoveSelfTest.WorkRecorders())
            {
                for (int i = 0; i < 10; i++) yield return null;
                for (int i = 0; i < 120; i++) { yield return null; rec.Record(sample); }
            }
            Say($"frame work, {what}: {sample.Format()}");
        }

        /// <summary>Opens <paramref name="id"/> from the <c>~</c> launcher and waits for <paramref name="window"/>.</summary>
        private IEnumerator OpenFromLauncher(string id, Func<GameEditorWindow?> window)
        {
            yield return Keys.Tap(Key.Backquote);
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (!DebugLauncher.Open && Time.realtimeSinceStartupAsDouble - t0 < 5.0) yield return null;
            if (!DebugLauncher.Open) { Finish(false, "the ~ launcher did not open"); yield break; }
            if (!DebugLauncher.Instance!.Choose(id)) { Finish(false, $"no {id} entry on the launcher"); yield break; }
            t0 = Time.realtimeSinceStartupAsDouble;
            while (window() is not { IsOpen: true, IsLoading: false } && Time.realtimeSinceStartupAsDouble - t0 < 15.0) yield return null;
            if (window() is not { IsOpen: true, IsLoading: false } w) { Finish(false, $"{id} did not finish opening"); yield break; }
            Say($"{id} open: {(w.LastOpenCold ? "cold" : "warm")} open {w.LastOpenMs.ToString("F1", CultureInfo.InvariantCulture)} ms + apply {w.LastApplyMs.ToString("F1", CultureInfo.InvariantCulture)} ms main thread ({w.LastLoadTotalMs.ToString("F1", CultureInfo.InvariantCulture)} ms total)");
        }

        private static IEnumerator CloseWindow(GameEditorWindow w)
        {
            w.Close();
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (w.Active && Time.realtimeSinceStartupAsDouble - t0 < 3.0) yield return null;
        }

        private static bool HasOpenMessage(Snapshot s)
        {
            foreach (var m in s.Messages) if (m.State is 1 or 2 && m.Text.Length > 0) return true;
            return false;
        }

        /// <summary>Reloads developer save 7 (the scene reads its messages again), talks to Keepa and returns what
        /// the game's message window shows (null when it never opened).</summary>
        private IEnumerator ReloadAndTalk(Action<string?> done)
        {
            var host = GameHost.Instance!;
            if (!host.Game!.RequestDevSave(7)) { Finish(false, "RequestDevSave(7): " + host.Game.LastError); yield break; }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 1.5) yield return null;
            yield return WaitField(90);
            if (!FieldReady()) { Finish(false, "the reloaded save never reached the field"); yield break; }
            for (int i = 0; i < 20; i++) yield return null;
            if (!host.Game.PickupTestTalk(KeepaWorker)) { Finish(false, "PickupTestTalk(7) failed"); yield break; }
            t0 = Time.realtimeSinceStartupAsDouble;
            string? body = null;
            while (Time.realtimeSinceStartupAsDouble - t0 < 12.0)
            {
                if (host.View.Current is { } s && HasOpenMessage(s) && Ui.Instance?.Messages.Body is { Length: > 0 } b) { body = b; break; }
                yield return null;
            }
            for (int i = 0; i < 30; i++) yield return null;
            if (Ui.Instance?.Messages.Body is { Length: > 0 } settled) body = settled;
            Say($"Keepa says: \"{body?.Replace('\n', ' ')}\"");
            yield return Shot(_mode == "edit" ? "05-keepa-edited.png" : "06-keepa-reverted.png");
            done(body);
        }

        private IEnumerator RunEdit()
        {
            yield return WaitField(150);
            if (!FieldReady()) { Finish(false, "never reached the field"); yield break; }
            yield return MeasureWork("both windows closed");

            // Kernel tables: cold open, the Potion, a power edit saved beside its original
            yield return OpenFromLauncher("kernel-editor", () => KernelEditorView.Instance);
            if (_finished) yield break;
            var kernel = KernelEditorView.Instance!;
            Say($"kernel tables: {kernel.State.Tables.Count} tables");
            if (kernel.State.Tables.Count < 20) { Finish(false, $"only {kernel.State.Tables.Count} kernel tables"); yield break; }
            if (!kernel.SelectTable("item", 0) || kernel.State.Current is not { } potion) { Finish(false, "no item 0: " + kernel.StatusText); yield break; }
            long power = potion.GetOriginalLong("power");
            long newPower = GameSettings.Int("kte-power", 10);
            Say($"item 0 {potion.Label}: power {power}");
            yield return Shot("01-kernel-potion.png");
            potion.SetDraft("power", newPower);
            SelfTestEditorMod.Claim(SelfTestEditorMod.Folder);
            if (!kernel.SaveCurrent()) { Finish(false, "kernel save: " + kernel.StatusText); yield break; }
            if (kernel.State.Current is not { } saved || saved.GetLong("power") != newPower || saved.GetOriginalLong("power") != power)
            { Finish(false, "the saved Potion doesn't read its new power beside the original"); yield break; }
            Say("kernel status: " + kernel.StatusText);
            yield return Shot("02-kernel-potion-saved.png");
            yield return CloseWindow(kernel);
            yield return OpenFromLauncher("kernel-editor", () => KernelEditorView.Instance);
            if (_finished) yield break;
            yield return CloseWindow(kernel);

            // Text: cold open, Besaid Beach, Keepa's lines with a marker
            yield return OpenFromLauncher("text-editor", () => TextEditorView.Instance);
            if (_finished) yield break;
            var text = TextEditorView.Instance!;
            Say($"text documents: {text.State.Documents.Count}, languages {string.Join(" ", text.State.Languages)}");
            if (!text.OpenDocument(Scene) || text.State.Current is not { } doc) { Finish(false, "open " + Scene + ": " + text.StatusText); yield break; }
            int edited = 0;
            foreach (var key in KeepaLines)
            {
                if (doc.Line(key) is not { Text: { } t }) continue;
                int nl = t.IndexOf('\n');
                if (nl < 0 || !t.StartsWith("Keepa", StringComparison.Ordinal)) continue;
                text.SetLineDraft(key, t.Substring(0, nl + 1) + Marker + " " + t.Substring(nl + 1));
                edited++;
            }
            if (edited == 0) { Finish(false, "no Keepa line found in " + Scene); yield break; }
            yield return Shot("03-text-keepa-draft.png");
            if (!text.SaveCurrent()) { Finish(false, "text save: " + text.StatusText); yield break; }
            Say("text status: " + text.StatusText);
            text.Search("ffxu edit");
            Say($"search 'ffxu edit': {text.State.Hits.Count} hit(s)");
            if (text.State.Hits.Count != edited) { Finish(false, $"search found {text.State.Hits.Count} edited lines, not {edited}"); yield break; }
            text.OpenDocument(Scene, "Keepa");
            yield return Shot("04-text-keepa-saved.png");
            yield return CloseWindow(text);
            yield return OpenFromLauncher("text-editor", () => TextEditorView.Instance);
            if (_finished) yield break;
            yield return CloseWindow(text);
            yield return MeasureWork("both windows closed again (built, hidden)");

            string? body = null;
            yield return ReloadAndTalk(b => body = b);
            if (_finished) yield break;
            if (body == null || !body.Contains(Marker)) { Finish(false, $"Keepa's line doesn't show the edit: \"{body}\""); yield break; }
            Finish(true, $"Potion power {power} -> {newPower} saved (applies after a restart); {edited} Keepa line(s) edited and shown in game");
        }

        private IEnumerator RunRevert()
        {
            yield return WaitField(150);
            if (!FieldReady()) { Finish(false, "never reached the field"); yield break; }
            yield return OpenFromLauncher("text-editor", () => TextEditorView.Instance);
            if (_finished) yield break;
            var text = TextEditorView.Instance!;
            if (!text.RevertWholeMod()) { Finish(false, "revert: " + text.StatusText); yield break; }
            Say("text status: " + text.StatusText);
            yield return CloseWindow(text);
            yield return OpenFromLauncher("kernel-editor", () => KernelEditorView.Instance);
            if (_finished) yield break;
            var kernel = KernelEditorView.Instance!;
            kernel.SelectTable("item", 0);
            long power = kernel.State.Current?.GetLong("power") ?? -1;
            long original = kernel.State.Current?.GetOriginalLong("power") ?? -2;
            Say($"Potion power after revert {power} (archive {original}), modified={kernel.State.Current?.Modified}");
            yield return Shot("07-kernel-potion-reverted.png");
            yield return CloseWindow(kernel);
            if (power != original) { Finish(false, "the Potion still reads an edited power"); yield break; }
            string modToml = Path.Combine(FileModDiscovery.ResolveModsFolder(GameSettings.Arg), "ffxu-editor", "mod.toml");
            if (File.Exists(modToml)) { Finish(false, "ffxu-editor is still there"); yield break; }

            string? body = null;
            yield return ReloadAndTalk(b => body = b);
            if (_finished) yield break;
            if (body == null || body.Contains(Marker)) { Finish(false, $"Keepa's line after revert: \"{body}\""); yield break; }
            Finish(true, $"reverted: Potion power {power}, Keepa's line is the archive's again");
        }
    }
}
