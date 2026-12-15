// FFXU (lane B375, overhead-badges): live self-check for the shared over-head badge row, Doom countdown & tick
// parity with the game, Classic vs Remastered looks, zero overlap against fiend bars/badges/HUD, smoothed head
// anchor jitter before vs after, and 3-enemy battle frame cost & zero steady-state allocations.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-overhead-badges --devsave=82 --battle=57,0,1 --party=00060301020405ff --mods --assume-focus
    /// [--overhead-shots=DIR] [--overhead-cost=S]</c>
    /// </summary>
    internal sealed class OverheadBadgesSelfTest : MonoBehaviour
    {
        private const int RikkuIndex = 6;
        private const uint CandleOfLifeId = 0x2030;
        private const int Confirm = 0x1c, Cancel = 0x2d, Triangle = 0x2f;
        private const int Up = 0xc8, Down = 0xd0;

        private string _folder = "", _bundled = "", _shots = "";
        private int _costSeconds = 5;
        private bool _started, _finish;
        private double _nextTap;
        private uint _tapAt;
        private string _menuSeen = "";
        private string _jitterSummary = "";
        private bool _jitterOk;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-overhead-badges") && string.IsNullOrEmpty(GameSettings.Arg("selftest-overhead-badges")))
                return;
            var test = new GameObject("Overhead badges check").AddComponent<OverheadBadgesSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-overhead-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-overhead-bundled");
            string shotsArg = GameSettings.Arg("overhead-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "overhead-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._costSeconds = Math.Max(0, GameSettings.Int("overhead-cost", 5));
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing bundled mods: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-overhead-stores");
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _shots, Path.Combine(Paths.Data, "selftest-overhead-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            foreach (var id in new[] { "boss-bars", "capture-helper", "ronso-hint" })
            {
                string src = Path.Combine(Application.streamingAssetsPath, "mods", id);
                if (!Directory.Exists(src)) throw new IOException($"missing bundled mod {src}");
                string dst = Path.Combine(_bundled, id);
                CopyDir(src, dst);
                string tomlPath = Path.Combine(dst, "mod.toml");
                if (File.Exists(tomlPath))
                {
                    string toml = File.ReadAllText(tomlPath).Replace("enabled = false", "enabled = true");
                    File.WriteAllText(tomlPath, toml);
                }
            }
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex == null) yield break;
            try
            {
                string file = Path.Combine(_shots, name + ".png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Debug.Log($"ffx selftest overhead-badges: picture {name}: {file}");
            }
            finally { Destroy(tex); }
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            ModRuntime mods = null;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                mods = ModRuntime.Instance;
                if (mods != null && mods.On
                    && mods.Host.Find("boss-bars") is { Running: true }
                    && mods.Host.Find("capture-helper") is { Running: true }
                    && mods.Host.Find("ronso-hint") is { Running: true })
                    break;
                yield return null;
            }
            if (mods == null || !mods.On) { Finish(false, "mods failed to start"); yield break; }

            // Wait for Calm Lands field to settle
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var s = host.View.Current;
                if (s != null && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading && s.World.PlayerControl)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - readySince > 1.0) break;
                }
                else readySince = -1;
                yield return null;
            }
            if (readySince < 0) { Finish(false, "field never settled"); yield break; }

            // Give Capture weapon to Tidus (0)
            if (!host.Game.SelfCheckGiveCapture(new byte[] { 0 }))
            { Finish(false, "SelfCheckGiveCapture refused: " + host.Game.LastError); yield break; }

            // Grant 5x Candle of Life (0x2030) for Rikku's Use -> Doom
            long ticket = host.Game.GrantItems(new[] { CandleOfLifeId }, new[] { 5u });
            if (ticket <= 0) { Finish(false, "GrantItems(Candle of Life) refused: " + host.Game.LastError); yield break; }
            double grantEnd = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < grantEnd)
            {
                var st = host.Game.GrantItemsResult(ticket, out string json);
                if (st == FfxGame.GrantState.Done) { Debug.Log("ffx selftest overhead-badges: grant " + json); break; }
                yield return null;
            }

            // Set party: Tidus (0), Rikku (6), Kimahri (3)
            if (GameSettings.Arg("party") is { Length: > 0 } partyHex)
            {
                var bytes = ParseHex(partyHex);
                if (bytes != null) host.Game.SetBattleParty(bytes);
            }
            else
            {
                host.Game.SetBattleParty(new byte[] { 0, 6, 3, 1, 2, 4, 5, 0xff });
            }

            var bParts = (GameSettings.Arg("battle") ?? "57,0,1").Split(',');
            int bf = int.Parse(bParts[0], CultureInfo.InvariantCulture);
            int bg = int.Parse(bParts[1], CultureInfo.InvariantCulture);
            int bn = int.Parse(bParts[2], CultureInfo.InvariantCulture);
            if (!host.Game.RequestBattle(bf, bg, bn))
            { Finish(false, $"RequestBattle({bf},{bg},{bn}) refused: {host.Game.LastError}"); yield break; }

            // Wait for battle command window ready
            double bStart = Time.realtimeSinceStartupAsDouble;
            while (!(host.View.Current is { } s && s.World.Battle && BattleData.Shared.View.InBattle && s.Menus.BattleWindow != 0))
            {
                if (Time.realtimeSinceStartupAsDouble - bStart > 60 || Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "battle never reached command window"); yield break; }
                yield return null;
            }
            for (int i = 0; i < 30; i++) yield return null;

            // Identify the Ronso-teachable enemy (target for Doom)
            int targetIdx = -1;
            int arenaEnemies = 0;
            foreach (var b in mods.State.Battlers)
            {
                if (!b.Enemy || b.Dead) continue;
                if (b.ArenaId >= 0) arenaEnemies++;
                if (b.RonsoRage != 0 && !mods.State.KimahriRages.Contains(b.RonsoRage) && targetIdx < 0)
                    targetIdx = b.Index;
            }
            if (targetIdx < 0) { Finish(false, "no Ronso-teachable living enemy found"); yield break; }
            if (mods.Host.Badges.CountForMod("capture-helper") == 0)
            { Finish(false, $"capture-helper registered 0 badges (ready={mods.State.CaptureReady}, arenaEnemies={arenaEnemies})"); yield break; }
            if (mods.Host.Badges.Find("ronso-hint", targetIdx, "ronso") == null)
            { Finish(false, $"ronso-hint missing badge on enemy #{targetIdx}"); yield break; }

            string overlapErr = CheckZeroOverlaps(mods, "remastered-initial");
            if (overlapErr != null) { Finish(false, overlapErr); yield break; }
            yield return Shot("remastered-initial");

            // Measure jitter BEFORE (raw head) vs AFTER (smoothed head) in the same live 3-enemy battle
            yield return MeasureJitter(mods);
            if (!_jitterOk) { Finish(false, "jitter check failed: " + _jitterSummary); yield break; }

            // Drive Rikku to Use Candle of Life (0x2030) on targetIdx to inflict Doom
            double doomDriveStart = Time.realtimeSinceStartupAsDouble;
            int doomInit = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline && Time.realtimeSinceStartupAsDouble - doomDriveStart < 60)
            {
                if (TryGetLiveDoom(targetIdx, out int dc, out int ds) && dc > 0)
                {
                    doomInit = dc;
                    Debug.Log($"ffx selftest overhead-badges: Doom active on #{targetIdx}: counter={dc} init={ds}");
                    break;
                }
                if (host.View.Current is { } s)
                {
                    if (!s.World.Battle) { Finish(false, "battle ended before Doom landed"); yield break; }
                    DriveRikkuCandle(host, s, targetIdx, Time.realtimeSinceStartupAsDouble);
                }
                yield return null;
            }
            if (doomInit <= 0) { Finish(false, $"timed out waiting for Doom on enemy #{targetIdx}"); yield break; }

            // Wait for battle camera / animation to return to command window with Doom badge settled
            double settleEnd = Time.realtimeSinceStartupAsDouble + 12.0;
            while (Time.realtimeSinceStartupAsDouble < settleEnd)
            {
                if (host.View.Current is { } s && s.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                    break;
                yield return null;
            }
            for (int i = 0; i < 20; i++) yield return null;

            if (!TryGetLiveDoom(targetIdx, out int liveDoom, out _))
            { Finish(false, "Doom vanished before verification"); yield break; }
            var doomBadge = mods.Host.Badges.Find(ModBadge.BuiltInModId, targetIdx, ModBadgeRegistry.DoomBadgeId);
            string expectedDoom = "DOOM " + liveDoom;
            if (doomBadge == null || doomBadge.Text != expectedDoom)
            { Finish(false, $"Remastered Doom badge mismatch: expected '{expectedDoom}', got '{doomBadge?.Text ?? "null"}'"); yield break; }

            overlapErr = CheckZeroOverlaps(mods, "remastered-doom");
            if (overlapErr != null) { Finish(false, overlapErr); yield break; }
            yield return Shot("remastered-doom");

            // Check Classic look: bare pulsing digits only, no extra counted-status pills
            if (LiveLook.Switchable)
            {
                LiveLook.Set(true, "overhead-badges selftest");
                for (int i = 0; i < 25; i++) yield return null;
                TryGetLiveDoom(targetIdx, out int classicLiveDoom, out _);
                var classicBadge = mods.Host.Badges.Find(ModBadge.BuiltInModId, targetIdx, ModBadgeRegistry.DoomBadgeId);
                string expClassic = classicLiveDoom.ToString(CultureInfo.InvariantCulture);
                if (classicBadge == null || !classicBadge.Bare || classicBadge.Text != expClassic)
                { Finish(false, $"Classic Doom badge mismatch: expected bare '{expClassic}', got bare={classicBadge?.Bare} text='{classicBadge?.Text ?? "null"}'"); yield break; }
                overlapErr = CheckZeroOverlaps(mods, "classic-doom");
                if (overlapErr != null) { Finish(false, overlapErr); yield break; }
                yield return Shot("classic-doom");

                LiveLook.Set(false, "overhead-badges selftest");
                for (int i = 0; i < 20; i++) yield return null;
            }

            // Defend until enemy #targetIdx acts and Doom counter ticks down
            int tickedDoom = liveDoom;
            double tickStart = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble < deadline && Time.realtimeSinceStartupAsDouble - tickStart < 45)
            {
                if (TryGetLiveDoom(targetIdx, out int cur, out _) && cur > 0 && cur < liveDoom)
                {
                    tickedDoom = cur;
                    break;
                }
                if (host.View.Current is { } s && s.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now >= _nextTap && unchecked(s.Update - _tapAt) >= 5)
                    {
                        host.TapUpdates(Triangle, 1);
                        _tapAt = s.Update;
                        _nextTap = now + 0.35;
                    }
                }
                yield return null;
            }
            if (tickedDoom >= liveDoom)
            { Finish(false, $"Doom counter did not tick below {liveDoom} within 45 s"); yield break; }
            for (int i = 0; i < 20; i++) yield return null;
            TryGetLiveDoom(targetIdx, out int finalDoom, out _);
            var tickedBadge = mods.Host.Badges.Find(ModBadge.BuiltInModId, targetIdx, ModBadgeRegistry.DoomBadgeId);
            string expTicked = "DOOM " + finalDoom;
            if (tickedBadge == null || tickedBadge.Text != expTicked)
            { Finish(false, $"Ticked Doom badge mismatch: expected '{expTicked}', got '{tickedBadge?.Text ?? "null"}'"); yield break; }
            overlapErr = CheckZeroOverlaps(mods, "remastered-doom-ticked");
            if (overlapErr != null) { Finish(false, overlapErr); yield break; }
            yield return Shot("remastered-doom-ticked");

            // Check 1.5x UI scale zero-overlap (apply via Ui.SetScale so panelSettings.scale updates live)
            float prevScale = UserSettings.Current.UiScale;
            UserSettings.Current.UiScale = 1.5f;
            Ui.Instance?.SetScale(1.5f);
            for (int i = 0; i < 25; i++) yield return null;
            Debug.Log($"ffx selftest overhead-badges: scale150 panelScale={Ui.Instance?.CurrentPanelScale:F3} screen={Screen.width}x{Screen.height}");
            overlapErr = CheckZeroOverlaps(mods, "remastered-scale150");
            yield return Shot("remastered-scale150");
            UserSettings.Current.UiScale = prevScale;
            Ui.Instance?.SetScale(prevScale);
            for (int i = 0; i < 15; i++) yield return null;
            if (overlapErr != null) { Finish(false, overlapErr); yield break; }

            // Check built-in Doom badge still renders when Lua mods are disabled
            ModRuntime.ForceOff = true;
            for (int i = 0; i < 25; i++) yield return null;
            var modsOffBadges = new List<ModHudView.DrawnBadgeInfo>();
            mods.CopyDrawnBadges(modsOffBadges);
            bool hasBuiltInDoom = false;
            Rect builtInDoomRect = default;
            bool builtInDoomBare = true;
            for (int i = 0; i < modsOffBadges.Count; i++)
                if (modsOffBadges[i].Battler == targetIdx && modsOffBadges[i].ModId == ModBadge.BuiltInModId && modsOffBadges[i].Id == ModBadgeRegistry.DoomBadgeId)
                {
                    hasBuiltInDoom = true;
                    builtInDoomRect = modsOffBadges[i].Rect;
                    builtInDoomBare = modsOffBadges[i].Bare;
                }
            Debug.Log($"ffx selftest overhead-badges: [mods-off] drawn badges={modsOffBadges.Count} hasBuiltInDoom={hasBuiltInDoom} rect={builtInDoomRect} bare={builtInDoomBare}");
            yield return Shot("remastered-mods-off");
            ModRuntime.ForceOff = false;
            double reloadEnd = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < reloadEnd)
            {
                if (mods.On
                    && mods.Host.Find("boss-bars") is { Running: true }
                    && mods.Host.Find("capture-helper") is { Running: true }
                    && mods.Host.Find("ronso-hint") is { Running: true })
                    break;
                yield return null;
            }
            for (int i = 0; i < 20; i++) yield return null;
            if (!hasBuiltInDoom) { Finish(false, "built-in Doom badge did not render with Lua mods disabled"); yield break; }
            if (!float.IsFinite(builtInDoomRect.x) || !float.IsFinite(builtInDoomRect.y)
                || builtInDoomRect.width < 10f || builtInDoomRect.height < 10f || builtInDoomBare)
            { Finish(false, $"built-in Doom badge rect invalid with Lua mods disabled: rect={builtInDoomRect} bare={builtInDoomBare}"); yield break; }

            // Measure 3-enemy battle cost (A/B/A/B badges off vs on)
            var costLines = new List<string>();
            if (_costSeconds > 0)
            {
                yield return MeasureCost(mods, _costSeconds, costLines);
                if (_finish) yield break;
            }

            Finish(true, $"ok (target #{targetIdx} Doom {liveDoom}->{finalDoom}, {_jitterSummary}"
                + (costLines.Count > 0 ? " | cost " + string.Join(" | ", costLines) : "") + ")");
        }

        private static bool TryGetLiveDoom(int battlerIdx, out int counter, out int init)
        {
            counter = init = 0;
            var view = BattleData.Shared.View;
            if (!view.InBattle) return false;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Index != battlerIdx) continue;
                if (!b.HasDoom || !b.HasStatusCounters) return false;
                counter = b.DoomCounter;
                init = b.DoomCounterInit;
                return true;
            }
            return false;
        }

        private string CheckZeroOverlaps(ModRuntime mods, string tag)
        {
            var badges = new List<ModHudView.DrawnBadgeInfo>();
            var groups = new List<ModHudView.DrawnGroupInfo>();
            mods.CopyDrawnBadges(badges);
            mods.HudView?.CopyDrawnGroups(groups);
            Debug.Log($"ffx selftest overhead-badges: [{tag}] drawn badges={badges.Count} groups={groups.Count}");
            if (badges.Count == 0) return $"[{tag}] expected drawn badges > 0";

            for (int i = 0; i < badges.Count; i++)
            {
                var a = badges[i];
                for (int j = i + 1; j < badges.Count; j++)
                {
                    var b = badges[j];
                    if (HudAvoidance.Intersects(a.Rect, b.Rect))
                        return $"[{tag}] badge overlap: {a.ModId}/{a.Id}@{a.Battler} ({a.Rect}) vs {b.ModId}/{b.Id}@{b.Battler} ({b.Rect})";
                }
                for (int g = 0; g < groups.Count; g++)
                {
                    var gr = groups[g];
                    if (HudAvoidance.Intersects(a.Rect, gr.Rect))
                        return $"[{tag}] badge/bar overlap: {a.ModId}/{a.Id}@{a.Battler} ({a.Rect}) vs {gr.ModId}/{gr.GroupId}@{gr.Battler} ({gr.Rect})";
                }
            }
            for (int i = 0; i < groups.Count; i++)
            {
                for (int j = i + 1; j < groups.Count; j++)
                {
                    if (HudAvoidance.Intersects(groups[i].Rect, groups[j].Rect))
                        return $"[{tag}] bar/bar overlap: {groups[i].GroupId} ({groups[i].Rect}) vs {groups[j].GroupId} ({groups[j].Rect})";
                }
            }
            return null;
        }

        private IEnumerator MeasureJitter(ModRuntime mods)
        {
            _jitterSummary = "";
            _jitterOk = true;
            var groups = new List<ModHudView.DrawnGroupInfo>();

            // BEFORE: raw animated head bone
            ModRuntime.DisableAnchorSmootherForTest = true;
            for (int i = 0; i < 15; i++) yield return null;
            var rawSteps = new List<double>(512);
            var prev = new Dictionary<int, Vector2>();
            for (int f = 0; f < 90; f++)
            {
                yield return null;
                mods.HudView?.CopyDrawnGroups(groups);
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    if (g.Battler < 0) continue;
                    var pos = new Vector2(g.Rect.x, g.Rect.y);
                    if (prev.TryGetValue(g.Battler, out var p)) rawSteps.Add((pos - p).magnitude);
                    prev[g.Battler] = pos;
                }
            }

            // AFTER: smoothed world+screen head anchor
            ModRuntime.DisableAnchorSmootherForTest = false;
            for (int i = 0; i < 45; i++) yield return null;
            var smoothSteps = new List<double>(512);
            prev.Clear();
            for (int f = 0; f < 90; f++)
            {
                yield return null;
                mods.HudView?.CopyDrawnGroups(groups);
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    if (g.Battler < 0) continue;
                    var pos = new Vector2(g.Rect.x, g.Rect.y);
                    if (prev.TryGetValue(g.Battler, out var p)) smoothSteps.Add((pos - p).magnitude);
                    prev[g.Battler] = pos;
                }
            }

            double rawMean = Mean(rawSteps), rawP95 = Pct(rawSteps, 0.95), rawMax = Pct(rawSteps, 1.0);
            double smMean = Mean(smoothSteps), smP95 = Pct(smoothSteps, 0.95), smMax = Pct(smoothSteps, 1.0);
            _jitterSummary = $"jitter raw mean {rawMean:F3}px/p95 {rawP95:F3}/max {rawMax:F3} -> smooth mean {smMean:F3}px/p95 {smP95:F3}/max {smMax:F3}";
            Debug.Log("ffx selftest overhead-badges: " + _jitterSummary);
            if (smoothSteps.Count == 0 || smP95 > Math.Max(0.5, rawP95 + 0.05)) _jitterOk = false;
        }

        private void DriveRikkuCandle(GameHost host, Snapshot s, int targetIdx, double now)
        {
            var m = s.Menus;
            var view = BattleData.Shared.View;
            var text = BattleData.Shared.Text;
            if (s.Messages.Count > 0)
            {
                if (now >= _nextTap && unchecked(s.Update - _tapAt) >= 5)
                {
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.35;
                }
                return;
            }
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor || text == null) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            if (m.BattleTarget.Open)
            {
                if (m.BattleTarget.Character == targetIdx)
                    host.TapUpdates(Confirm, 1);
                else
                    BattleData.Shared.PickTarget?.Invoke(targetIdx, true);
                _tapAt = s.Update;
                _nextTap = now + 0.45;
                return;
            }

            if (m.BattleCharacter != RikkuIndex)
            {
                host.TapUpdates(Triangle, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.35;
                return;
            }

            if (m.BattleDepth > 0)
            {
                // First check if Candle of Life (0x2030) is in the open list (depth 2 under Special -> Use, or depth 1 if Use is top-level)
                int idx = FindCellById(view.List, (int)CandleOfLifeId);
                if (idx >= 0)
                {
                    int key = CommandList.Step(view.List.Cursor, idx, view.List.Columns, view.List.Count);
                    if (key == 0) Debug.Log($"ffx selftest overhead-badges: confirming Candle of Life at depth={m.BattleDepth} idx={idx}");
                    host.TapUpdates(key == 0 ? Confirm : key, 1);
                    _tapAt = s.Update;
                    _nextTap = now + (key == 0 ? 0.35 : 0.12);
                    return;
                }
                // Otherwise, if we're in Special (depth 1), find and confirm "Use"
                int useIdx = FindCellByName(view.List, text, "Use");
                if (useIdx >= 0)
                {
                    int key = CommandList.Step(view.List.Cursor, useIdx, view.List.Columns, view.List.Count);
                    if (key == 0) Debug.Log($"ffx selftest overhead-badges: confirming Use at depth={m.BattleDepth} idx={useIdx}");
                    host.TapUpdates(key == 0 ? Confirm : key, 1);
                    _tapAt = s.Update;
                    _nextTap = now + (key == 0 ? 0.35 : 0.12);
                    return;
                }
                host.TapUpdates(Cancel, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.35;
                return;
            }

            int useRow = FindRow(m, text, "Use");
            if (useRow < 0) useRow = FindRow(m, text, "Special");
            if (useRow < 0) { Finish(false, "Rikku's command menu has neither 'Use' nor 'Special' row"); return; }
            int press = m.BattleCursor == useRow ? Confirm : m.BattleCursor < useRow ? Down : Up;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.35;
            if (press == Confirm && !settled) return;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
        }

        private static int FindCellByName(CommandList list, UiText text, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Id == ListCell.Empty || c.Usable < 0) continue;
                if (string.Equals(text.Kernel(c.Id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static int FindRow(Menus m, UiText text, string name)
        {
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                if (string.Equals(text.Kernel(id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static int FindCellById(CommandList list, int itemId)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Id == itemId && c.Usable >= 0) return i;
            }
            return -1;
        }

        private static byte[] ParseHex(string hex)
        {
            hex = hex.Trim();
            if (hex.Length == 0 || (hex.Length & 1) != 0) return null;
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++)
                if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b[i]))
                    return null;
            return b;
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, List<string> lines)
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
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    mods.Host.SetEnabled("capture-helper", on);
                    mods.Host.SetEnabled("ronso-hint", on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;

                    var gap = new List<double>(4096); var work = new List<double>(4096);
                    var renderMs = new List<double>(4096); var gpuMs = new List<double>(4096);
                    var modMs = new List<double>(4096); var modBytes = new List<double>(4096);
                    var gcBytes = new List<double>(4096);
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double g = Ms(gpu);
                        if (g > 0) gpuMs.Add(g);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gcKnown)
                        {
                            long gcNow = AllocCounter.TotalBytes();
                            if (gcNow >= gcLast) { gcBytes.Add(gcNow - gcLast); gcLast = gcNow; }
                            else gcKnown = false;
                        }
                    }
                    string line = $"{name} (frames {gap.Count}, badges {mods.HudBadgesShown}): mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    lines.Add(line);
                    Debug.Log("ffx selftest overhead-badges: cost " + line);
                }
            }
            finally
            {
                mods.Host.SetEnabled("capture-helper", true);
                mods.Host.SetEnabled("ronso-hint", true);
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }

        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0;
            double s = 0;
            for (int i = 0; i < v.Count; i++) s += v[i];
            return s / v.Count;
        }

        private static double Pct(List<double> v, double p)
        {
            if (v.Count == 0) return 0;
            var copy = new List<double>(v);
            copy.Sort();
            int idx = Math.Min(copy.Count - 1, (int)(copy.Count * p));
            return copy[idx];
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
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-overhead-badges: {why})";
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
