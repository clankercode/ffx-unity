#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.PartyPicker;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TextCore.Text;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Glyph warm-up &amp; first-open measurement self-check (lane B263):
    /// <c>--selftest-glyph-warmup --devsave=N [--language=CODE] [--glyph-audit]</c>.
    /// <para>
    /// Measures boot <c>TryAddCharacters</c> cost, then measures first-open main-thread work, GC allocation, and
    /// dynamic font atlas growth (new characters and atlas pages added to Lato) when opening menus that show
    /// runtime-decoded game text: Triangle main menu, Items, Abilities, Equipment, and Esc › Rename characters.
    /// With <c>--glyph-audit</c>, scans decoded game text across Western languages afterwards and benchmarks
    /// warming any missing Lato glyphs on a fresh font asset.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class GlyphWarmupSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, DownScan = 0xd0;
        private const int ItemsId = 0, AbilitiesId = 1, EquipmentId = 2;
        private const double StallSeconds = 5.0;

        private bool _audit, _done, _warmGameGlyphs, _earlyOpen;
        // Menus whose first open grew the Lato atlas (a glyph the boot warm-up missed): the run fails on any.
        private readonly List<string> _grew = new();
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("GlyphWarmup");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-glyph-warmup") || GameSettings.Arg("selftest-glyph-warmup") != null)
                new GameObject("Glyph warmup self-check").AddComponent<GlyphWarmupSelfTest>();
        }

        private void Awake()
        {
            _audit = GameSettings.Flag("glyph-audit");
            _warmGameGlyphs = !GameSettings.Flag("no-warm-game-glyphs");
            // Review of B269: hold the sliced glyph warm-up so the first menu opens with glyphs still queued (a menu
            // opened in the ~20 updates after boot or a language change); the open must take them in one batch.
            _earlyOpen = GameSettings.Flag("glyph-early-open");
            if (_earlyOpen) PauseView.HoldGlyphSlicesForTest = true;
        }

        private void OnDestroy() { if (_earlyOpen) PauseView.HoldGlyphSlicesForTest = false; }

        private IEnumerator Start()
        {
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu && (ui.Pause.Warm || _earlyOpen && ui.Pause.HasPendingGlyphWarm))
                {
                    break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control and warm Esc menu"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            var game = host!.Game!;
            var font = ui!.TextFontForTest;
            var s0 = host.View.Current!;
            string lang = MessageView.LanguageCode(s0.World.Language);
            string stepList = string.Join(",", ui.Pause.WarmGlyphsStepMs.Select(ms => ms.ToString("F2", CultureInfo.InvariantCulture)));
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest glyph-warmup: ready lang={0} map={1} screen={2}x{3} bootWarmMs={4:F3} bootWarmMaxMs={5:F3} bootWarmSteps={6} langWarmMs={7:F3} langWarmMaxMs={8:F3} chars={9} atlases={10} stepsMs=[{11}]",
                lang, s0.World.Map, Screen.width, Screen.height,
                ui.Pause.WarmGlyphsMs, ui.Pause.WarmGlyphsMaxStepMs, ui.Pause.WarmGlyphsSteps,
                ui.Pause.WarmLanguageGlyphsMs, ui.Pause.WarmLanguageGlyphsMaxStepMs,
                font != null ? font.characterTable.Count : -1,
                font != null ? font.atlasTextureCount : -1,
                stepList));

            if (_earlyOpen)
            {
                // 0. Triangle opened while glyphs are still queued: the fallback warms them in one call before the menu's
                // layout, and the layout itself adds nothing.
                int flushes = ui.Pause.GlyphFlushes;
                Debug.Log($"ffx selftest glyph-warmup: early open with the Esc menu warm={ui.Pause.Warm}, glyphs queued={ui.Pause.HasPendingGlyphWarm}");
                yield return MeasureMenuOpen("early-triangle", font,
                    () => host.TapUpdates(TriangleScan),
                    () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                    settleFrames: 25, exclude: () => ui.Pause.GlyphFlushChars);
                if (_done) yield break;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx selftest glyph-warmup: early open fallback flushes={0} added={1} ms={2:F3} queued after={3}",
                    ui.Pause.GlyphFlushes - flushes, ui.Pause.GlyphFlushAdded, ui.Pause.GlyphFlushMs, ui.Pause.HasPendingGlyphWarm));
                if (ui.Pause.GlyphFlushes == flushes || ui.Pause.HasPendingGlyphWarm)
                { Finish(false, "early open: the queued glyphs were not warmed at the menu's open"); yield break; }
                PauseView.HoldGlyphSlicesForTest = false;
                for (int k = 0; k < 4 && host.View.Current is { } c0 && c0.Menus.MainMask != 0; k++)
                {
                    SelfTestInput.TapIfIdle(host, CancelScan);
                    yield return WaitSeconds(0.35);
                }
                yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0 && ui.Pause.Warm, "close early Triangle, Esc menu warm");
                if (_done) yield break;
                yield return WaitSeconds(0.4);
            }

            // 1. Triangle main menu (party names, place name)
            yield return MeasureMenuOpen("triangle", font,
                () => host.TapUpdates(TriangleScan),
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                settleFrames: 25);
            if (_done) yield break;
            yield return WaitSeconds(0.4);

            // 2. Triangle › Items (item names & help descriptions)
            if (HasOption(host, ItemsId))
            {
                yield return WalkMainCursor(host, ItemsId);
                if (_done) yield break;
                yield return MeasureMenuOpen("items", font,
                    () => host.TapUpdates(ConfirmScan),
                    () => ui.Field.ItemsPage.Open && ui.Field.ItemsPage.State.InputReady);
                if (_done) yield break;
                yield return WaitSeconds(0.2);
                // Double-Back closes Items (list -> top bar -> Triangle).
                for (int k = 0; k < 4 && ui.Field.ItemsPage.Open; k++)
                {
                    SelfTestInput.TapIfIdle(host, CancelScan);
                    yield return WaitSeconds(0.35);
                }
                yield return WaitUntil(() => !ui.Field.ItemsPage.Open && host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0, "close Items");
                if (_done) yield break;
                yield return WaitSeconds(0.3);
            }

            // 3. Triangle › Abilities (member picker -> ability names & descriptions)
            if (HasOption(host, AbilitiesId))
            {
                yield return OpenMemberPage(host, ui, font, AbilitiesId, 2, "abilities");
                if (_done) yield break;
            }

            // 4. Triangle › Equipment (member picker -> weapon/armour names & auto-abilities)
            if (HasOption(host, EquipmentId))
            {
                yield return OpenMemberPage(host, ui, font, EquipmentId, 4, "equipment");
                if (_done) yield break;
            }

            // Close Triangle
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "close Triangle");
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            // 5. Esc › Rename characters (all 18 character/aeon names)
            ui.Pause.Open(host, game, false);
            yield return WaitUntil(() => ui.Pause.Blocking && ui.Pause.Screen == "Home", "open Esc");
            if (_done) yield break;
            yield return WaitFrames(4);

            yield return MeasureMenuOpen("rename", font,
                () => ui.Pause.SelectHome(PauseView.HomeRow.Rename),
                () => ui.CharacterRename.IsOpen && ui.CharacterRename.RowsForTest.Count > 0);
            if (_done) yield break;

            // Toggle Show all to draw all 18 party + aeon names.
            yield return MeasureMenuOpen("rename-all", font,
                () => ui.CharacterRename.ToggleShowAllForTest(),
                () => ui.CharacterRename.ShowAllForTest && ui.CharacterRename.RowsForTest.Count == CharacterRenameModel.CharacterCount);
            if (_done) yield break;

            ui.CharacterRename.GoBack();
            yield return WaitUntil(() => !ui.CharacterRename.IsOpen && ui.Pause.Screen == "Home", "close Rename");
            if (_done) yield break;
            ui.Pause.Resume();
            yield return WaitUntil(() => !ui.Pause.Blocking, "resume Esc");
            if (_done) yield break;

            // Optional full audit of decoded game text across Western languages.
            if (_audit) RunAudit(game, host.View.Current!);

            // Review of B269: is the first slice's ~3.4 ms Mono JIT? By now TryAddCharacters is long compiled, so a fresh
            // font asset's first 2-glyph add shows what a first add costs without JIT (atlas texture creation).
            var lato = Resources.Load<Font>("Lato-Regular");
            if (lato != null)
            {
                var fresh = FontAsset.CreateFontAsset(lato);
                try
                {
                    long j0 = Stopwatch.GetTimestamp();
                    fresh.TryAddCharacters(PauseView.WarmGlyphs.Substring(0, 2), out _);
                    long j1 = Stopwatch.GetTimestamp();
                    fresh.TryAddCharacters(PauseView.WarmGlyphs.Substring(2, 2), out _);
                    long j2 = Stopwatch.GetTimestamp();
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx selftest glyph-warmup: fresh asset after JIT: first 2-glyph add {0:F3} ms, second {1:F3} ms (boot step 1 {2})",
                        (j1 - j0) * 1000.0 / Stopwatch.Frequency, (j2 - j1) * 1000.0 / Stopwatch.Frequency,
                        ui.Pause.WarmGlyphsStepMs.Count > 0 ? ui.Pause.WarmGlyphsStepMs[0].ToString("F3", CultureInfo.InvariantCulture) : "-"));
                }
                finally { Destroy(fresh); }
            }

            string boot = string.Format(CultureInfo.InvariantCulture,
                "bootWarmMs={0:F3} bootWarmMaxMs={1:F3} bootWarmSteps={2}",
                ui.Pause.WarmGlyphsMs, ui.Pause.WarmGlyphsMaxStepMs, ui.Pause.WarmGlyphsSteps);
            // With the warm-up on, no menu's first open may add a glyph (review of B263: the check could not fail).
            if (_warmGameGlyphs && _grew.Count > 0)
            {
                Finish(false, $"lang={lang} {boot}: the Lato atlas grew on first open of {string.Join(", ", _grew)}");
                yield break;
            }
            Finish(true, $"lang={lang} {boot}{(_warmGameGlyphs ? "" : " (warm-up off: growth reported only)")}");
        }

        private IEnumerator OpenMemberPage(GameHost host, Ui ui, FontAsset? font, int optionId, int bit, string label)
        {
            yield return WalkMainCursor(host, optionId);
            if (_done) yield break;
            host.TapUpdates(ConfirmScan);
            var picker = ui.Field.Picker;
            yield return WaitUntil(() => picker.Mode == PickerMode.Select && picker.State.InputReady, $"{label} picker opens");
            if (_done) yield break;
            yield return WaitFrames(4);

            yield return MeasureMenuOpen(label, font,
                () => host.TapUpdates(ConfirmScan),
                () => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << bit)) != 0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            // Leave page -> picker -> Triangle
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << bit)) == 0, $"leave {label}");
            if (_done) yield break;
            yield return WaitSeconds(0.2);
            if (picker.Mode == PickerMode.Select)
            {
                picker.BackForTest();
                yield return WaitUntil(() => picker.Mode == PickerMode.None, $"close {label} picker");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
            }
        }

        private IEnumerator MeasureMenuOpen(string label, FontAsset? font, Action trigger, Func<bool> ready, int settleFrames = 12,
            Func<string>? exclude = null)
        {
            var beforeChars = SnapshotChars(font);
            int atlasesBefore = font != null ? font.atlasTextureCount : 0;

            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var fps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS", 4);
            bool gcKnown = AllocCounter.Available;
            long gc0 = gcKnown ? AllocCounter.TotalBytes() : 0;

            var frames = new List<double>(64);
            double worst = 0;
            int worstFrame = -1;

            trigger();
            int serial = ++_waitSerial;
            int settle = -1;
            int frameIdx = 0;
            while (true)
            {
                yield return null;
                frameIdx++;
                if (main.Valid && main.Count > 0)
                {
                    double w = Math.Max(0, main.LastValue
                        - (wait.Valid ? wait.LastValue : 0)
                        - (fps.Valid ? fps.LastValue : 0)) * 1e-6;
                    frames.Add(w);
                    if (w > worst) { worst = w; worstFrame = frameIdx; }
                }
                if (settle < 0)
                {
                    if (ready()) settle = settleFrames;
                    else if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"open {label}", serial, StallSeconds, $"{label} ready"))
                    { main.Dispose(); wait.Dispose(); fps.Dispose(); Finish(false, _stall.Message); yield break; }
                }
                else if (--settle <= 0)
                {
                    break;
                }
            }

            long gcDelta = gcKnown ? Math.Max(0, AllocCounter.TotalBytes() - gc0) : -1;
            main.Dispose(); wait.Dispose(); fps.Dispose();

            var afterChars = SnapshotChars(font);
            int atlasesAfter = font != null ? font.atlasTextureCount : 0;
            // glyphs the early-open fallback warmed in its one batch are not layout growth
            string skip = exclude?.Invoke() ?? "";
            var added = afterChars.Where(cp => !beforeChars.Contains(cp) && skip.IndexOf((char)cp) < 0).OrderBy(cp => cp).ToArray();
            string addedStr = added.Length == 0
                ? "none"
                : string.Join(" ", added.Select(cp => $"'{(char)cp}'(U+{cp:X4})"));
            if (added.Length > 0) _grew.Add($"{label} ({addedStr})");
            double mean = frames.Count > 0 ? frames.Average() : 0;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest glyph-warmup: open {0}: worst={1:F2}ms (frame {2}/{3}) mean={4:F2}ms gc={5:F2}MB chars=+{6} atlases={7}->{8} added=[{9}]",
                label, worst, worstFrame, frames.Count, mean,
                gcDelta >= 0 ? gcDelta / (1024.0 * 1024.0) : -1.0,
                added.Length, atlasesBefore, atlasesAfter, addedStr));
        }

        private static HashSet<uint> SnapshotChars(FontAsset? font)
        {
            var set = new HashSet<uint>();
            if (font == null) return set;
            var tbl = font.characterTable;
            for (int i = 0; i < tbl.Count; i++) set.Add(tbl[i].unicode);
            return set;
        }

        private void RunAudit(FfxGame game, Snapshot s)
        {
            string[] langs = { "us", "fr", "de", "it", "sp" };
            var allMissing = new SortedSet<char>();
            var usMissing = new SortedSet<char>();
            foreach (string code in langs)
            {
                var found = new SortedSet<char>();
                string langGlyphs = PauseView.LanguageGlyphs(code);
                void Scan(string? text)
                {
                    if (string.IsNullOrEmpty(text)) return;
                    string clean = MessageView.Clean(text!);
                    foreach (char c in clean)
                    {
                        if (c >= 0x80 && !IsCjk(c)
                            && PauseView.WarmGlyphs.IndexOf(c) < 0
                            && PauseView.FallbackGlyphs.IndexOf(c) < 0
                            && langGlyphs.IndexOf(c) < 0)
                        {
                            found.Add(c);
                            allMissing.Add(c);
                            if (code == "us") usMissing.Add(c);
                        }
                    }
                }

                // Party & aeon names from save
                for (int i = 0; i < s.Save.Members.Count; i++)
                    Scan(game.DecodeText(s.Save.Members[i].Name, code));

                // Kernel tables: item (2), command (3), monmagic1 (4), monmagic2 (6), a_ability (8), important (0xa)
                int[] prefixes = { 0x2000, 0x3000, 0x4000, 0x6000, 0x8000, 0xa000 };
                int[] counts = { 0x100, 0x200, 0x200, 0x200, 0x100, 0x100 };
                for (int p = 0; p < prefixes.Length; p++)
                {
                    for (int idx = 0; idx < counts[p]; idx++)
                    {
                        int id = prefixes[p] | idx;
                        Scan(game.KernelName(id, code));
                        Scan(game.KernelHelp(id, code));
                    }
                }

                // Sphere grid node names
                for (int k = 0; k < 128; k++) Scan(game.GridNodeName(k, code));

                // Weapon/armour names
                for (int rec = 0; rec < 256; rec++)
                    for (int chr = 0; chr < 7; chr++)
                        Scan(game.WeaponName((uint)rec | ((long)chr << 16), code));

                string list = string.Join(" ", found.Select(c => $"'{c}'(U+{(int)c:X4})"));
                Debug.Log($"ffx selftest glyph-warmup: audit lang={code} unwarmed={found.Count} [{list}]");
            }

            // Measure single-call TryAddCharacters cost on fresh Lato-Regular FontAssets (3-run median per variant).
            var ttf = Resources.Load<Font>("Lato-Regular");
            if (ttf != null)
            {
                double baseMs = BenchSingleCall(ttf, "base", PauseView.WarmGlyphs, 0);
                foreach (string code in new[] { "de", "fr", "it", "sp" })
                    BenchSingleCall(ttf, $"single-{code}", PauseView.WarmGlyphs + PauseView.LanguageGlyphs(code), baseMs);
                string allWestern = string.Concat(new[] { "de", "fr", "it", "sp" }.SelectMany(PauseView.LanguageGlyphs).Distinct());
                BenchSingleCall(ttf, "single-all-western", PauseView.WarmGlyphs + allWestern, baseMs);
            }
        }

        private static double BenchSingleCall(Font ttf, string label, string chars, double refBaseMs)
        {
            const int Runs = 3;
            var times = new double[Runs];
            int charCount = 0, atlases = 0;
            bool allOk = true;
            string missAll = "";
            for (int r = 0; r < Runs; r++)
            {
                var fa = FontAsset.CreateFontAsset(ttf);
                try
                {
                    long t0 = Stopwatch.GetTimestamp();
                    bool ok = fa.TryAddCharacters(chars, out string miss);
                    times[r] = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    allOk &= ok;
                    if (!string.IsNullOrEmpty(miss)) missAll += miss;
                    charCount = fa.characterTable.Count;
                    atlases = fa.atlasTextureCount;
                }
                finally
                {
                    Destroy(fa);
                }
            }
            Array.Sort(times);
            double med = times[Runs / 2];
            double delta = refBaseMs > 0 ? med - refBaseMs : 0;
            string missStr = string.IsNullOrEmpty(missAll)
                ? "none"
                : string.Join(" ", missAll.Distinct().Select(c => $"'{c}'(U+{(int)c:X4})"));
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest glyph-warmup: bench {0} len={1} median={2:F3}ms (delta={3:+0.000;-0.000;0.000}ms runs={4:F3}/{5:F3}/{6:F3}) ok={7} chars={8} atlases={9} notInLato=[{10}]",
                label, chars.Length, med, delta, times[0], times[1], times[2], allOk, charCount, atlases, missStr));
            return med;
        }

        private static bool IsCjk(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xFF00 && c <= 0xFFEF);

        private static bool HasOption(GameHost host, int id)
        {
            if (host.View.Current is not { } s) return false;
            foreach (var o in s.Menus.MainOptionList) if (o.Id == id && o.Enabled) return true;
            return false;
        }

        private IEnumerator WalkMainCursor(GameHost host, int optionId)
        {
            var s = host.View.Current!;
            int target = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
                if (s.Menus.MainOptionList[i].Id == optionId && s.Menus.MainOptionList[i].Enabled) { target = i; break; }
            if (target < 0) { Finish(false, $"option {optionId} not offered"); yield break; }

            int serial = ++_waitSerial;
            while (true)
            {
                var cs = host.View.Current;
                if (cs == null || (cs.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during cursor walk"); yield break; }
                if (cs.Menus.MainCursor == target) yield break;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"walk cursor to option {optionId}", serial, StallSeconds, $"at {cs.Menus.MainCursor} want {target}"))
                { Finish(false, _stall.Message); yield break; }
                host.TapUpdates(DownScan);
                yield return WaitUpdates(host, 6);
            }
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, StallSeconds, step))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest glyph-warmup: {(pass ? "PASS" : "FAIL")} ({note})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
