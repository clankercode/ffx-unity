// FFXU (lane B320, boss-bars): live self-check and clip/cost harness for Mod API 14 and the bundled boss-bars Lua mod.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B494: the row math of the boss-bars self-test's hitch line. The frame-time recorders (main work, render,
    /// GPU, present waits) report a frame some frames after it ran, so a row read at its own index shows an earlier
    /// frame's work: B491's line put FINAL FORM's first frame's 18-33 ms five rows later, on "the 4th frame after the
    /// word was first drawn". The capture's first frame holds the main thread for <see cref="LagHoldMs"/> once, which
    /// makes the delay measurable (<see cref="RecorderLag"/>) at no cost to the battle; the rows are then read moved by
    /// it (<see cref="ShiftedRows"/>), and each frame's gap and bytes come from the row after its work
    /// (<see cref="PlacedFrames"/>).
    /// </summary>
    public static class BossBarsHitchLine
    {
        /// <summary>How long the capture's first frame holds the main thread, in ms.</summary>
        public const double LagHoldMs = 60.0;

        /// <summary>
        /// How many frames late the frame-time recorders report, given the main work rows of a capture whose first frame
        /// held the main thread for <see cref="LagHoldMs"/>: the row with the most work of the first <paramref name="span"/>
        /// rows that is at least that long. -1 when none is.
        /// </summary>
        public static int RecorderLag(List<double> work, int span = 16)
        {
            int best = -1;
            for (int i = 0; i < span && i < work.Count; i++)
                if (work[i] >= LagHoldMs && (best < 0 || work[i] > work[best])) best = i;
            return best;
        }

        /// <summary>
        /// <paramref name="values"/> moved <paramref name="lag"/> rows earlier, so row i holds what the recorders
        /// reported for frame i; the last rows are not in yet (-1). With a lag below zero the list itself is returned.
        /// </summary>
        public static List<double> ShiftedRows(List<double> values, int lag)
        {
            if (lag <= 0) return values;
            var shifted = new List<double>(values.Count);
            for (int i = 0; i < values.Count; i++) shifted.Add(i + lag < values.Count ? values[i + lag] : -1);
            return shifted;
        }

        /// <summary>
        /// Lane B494: <paramref name="count"/> frames from the one a watermark was placed on, each as
        /// "+k work w gap g alloc b". The HUD places in LateUpdate and the capture samples its rows just before that, so
        /// the capture first shows the word in the frame after it was placed: that earlier frame is +0. The recorders
        /// (read moved by their delay) give frame i's work at row i, while the gap and the bytes are sampled in frame i's
        /// next row. A number a list does not reach is "n/a".
        /// </summary>
        public static string PlacedFrames(List<double> work, List<double> gap, List<double> bytes, int placedAt, int count)
        {
            var sb = new System.Text.StringBuilder(count * 44);
            for (int k = 0; k < count; k++)
            {
                if (k > 0) sb.Append("; ");
                int i = placedAt + k;
                sb.Append('+').Append(k.ToString(CultureInfo.InvariantCulture))
                    .Append(" work ").Append(Row(work, i, "F1"))
                    .Append(" gap ").Append(Row(gap, i + 1, "F1"))
                    .Append(" alloc ").Append(Row(bytes, i + 1, "F0"));
            }
            return sb.ToString();
        }

        private static string Row(List<double> values, int index, string format)
        {
            if (index < 0 || index >= values.Count || values[index] < 0) return "n/a";
            return values[index].ToString(format, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// <c>--selftest-boss-bars=boss|fiends|classic|cost|shot --devsave=N --battle=F,G,N --mods --assume-focus
    /// [--boss-bars-shots=DIR] [--boss-bars-shot-tag=NAME] [--boss-bars-attack] [--boss-bars-sensor]
    /// [--boss-bars-clip=SECONDS] [--boss-bars-cost=SECONDS] [--boss-bars-peers]</c>:
    /// runs the bundled <c>boss-bars</c> mod (alongside <c>encounters</c> to verify priority suppression) on a live
    /// battle, verifies the Herald boss bar / fiend plates, HP drain &amp; chip animation, Sensor HP visibility toggle,
    /// Remastered and Classic looks, optional 60 fps frame clips, and A/B/A/B CPU/GPU cost.
    /// </summary>
    internal sealed class BossBarsSelfTest : MonoBehaviour
    {
        private const string ModId = "boss-bars";
        private const string EncountersId = "encounters";
        private const int ConfirmKey = 0x1c;

        private string _mode = "";
        private string _folder = "", _bundled = "", _stores = "", _shots = "", _shotTag = "", _ovStyle = "";
        private int _costSeconds, _clipSeconds;
        private bool _doAttack, _doSensor, _doPeers, _doPhases, _doKill, _doOverkill, _forceClassic;
        private bool _started, _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-boss-bars") is not { Length: > 0 } mode) return;
            var test = new GameObject("Boss bars check").AddComponent<BossBarsSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-bossbars-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-bossbars-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-bossbars-stores");
            string shotsArg = GameSettings.Arg("boss-bars-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "boss-bars-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._shotTag = GameSettings.Arg("boss-bars-shot-tag") ?? test._mode;
            test._costSeconds = GameSettings.Int("boss-bars-cost", 0);
            test._clipSeconds = GameSettings.Int("boss-bars-clip", 0);
            var cmdArgs = Environment.GetCommandLineArgs();
            test._doAttack = GameSettings.HasFlag(cmdArgs, "boss-bars-attack");
            test._doSensor = GameSettings.HasFlag(cmdArgs, "boss-bars-sensor");
            test._doPeers = GameSettings.HasFlag(cmdArgs, "boss-bars-peers");
            test._doPhases = GameSettings.HasFlag(cmdArgs, "boss-bars-phases");
            test._doKill = GameSettings.HasFlag(cmdArgs, "boss-bars-kill");
            test._doOverkill = GameSettings.HasFlag(cmdArgs, "boss-bars-overkill");
            test._ovStyle = GameSettings.Arg("boss-bars-ov-style") ?? "";
            test._forceClassic = test._mode == "classic" || GameSettings.HasFlag(cmdArgs, "boss-bars-classic");
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing boss-bars mod folder: " + e.Message);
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

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);

            string srcBoss = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(srcBoss)) throw new IOException($"missing bundled mod folder {srcBoss}");
            CopyDir(srcBoss, Path.Combine(_bundled, ModId));

            // Also enable encounters in the same run to verify priority suppression live
            string srcEnc = Path.Combine(Application.streamingAssetsPath, "mods", EncountersId);
            if (Directory.Exists(srcEnc))
            {
                string dstEnc = Path.Combine(_bundled, EncountersId);
                CopyDir(srcEnc, dstEnc);
                string toml = Path.Combine(dstEnc, "mod.toml");
                if (File.Exists(toml))
                {
                    string txt = File.ReadAllText(toml);
                    if (txt.Contains("enabled = false"))
                        File.WriteAllText(toml, txt.Replace("enabled = false", "enabled = true"));
                }
            }
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 6; i++) yield return null;
            Debug.Log($"ffx selftest boss-bars: picture {name}: {file}");
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 220);

            if (_forceClassic)
            {
                LiveLook.Set(true, "selftest-boss-bars");
            }

            ModRuntime mods = null;
            double modWait = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - modWait > 15)
                {
                    Finish(false, $"boss-bars never loaded (loader on: {mods?.On})");
                    yield break;
                }
                yield return null;
                mods = ModRuntime.Instance;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, "boss-bars failed: " + mod.Error); yield break; }
            if (mods.Host.Handles(ModEvent.Frame))
            {
                Finish(false, "boss-bars must not hold a per-frame Lua handler");
                yield break;
            }
            Debug.Log($"ffx selftest boss-bars: loaded (classic={LiveLook.Classic}, settings={mod.DeclaredSettings.Count})");

            if (_doPeers) mods.Host.SetModSettingValue(ModId, "multiboss_layout", "peers");
            if (!string.IsNullOrEmpty(_ovStyle)) mods.Host.SetModSettingValue(ModId, "overkill_style", _ovStyle);

            if (GameSettings.Arg("battle") is not { Length: > 0 } battleArg)
            {
                Finish(false, "--battle=F,G,N is needed");
                yield break;
            }
            string[] parts = battleArg.Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            {
                Finish(false, $"bad --battle={battleArg}");
                yield break;
            }

            // Wait for field control
            double readySince = -1, fieldWait = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - fieldWait > 120) { Finish(false, "field never gave control"); yield break; }
                if (host.View.Current is { } fs && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0)
                {
                    if (readySince < 0) readySince = now;
                    if (now - readySince > 1.0) break;
                }
                else readySince = -1;
                yield return null;
            }

            if (FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } missing)
            {
                Finish(false, missing);
                yield break;
            }

            if (GameSettings.Arg("party") is { Length: 16 } partyHex)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(partyHex.Substring(2 * i, 2), 16);
                Debug.Log(host.Game.SetBattleParty(bytes)
                    ? $"ffx selftest boss-bars: battle party {partyHex}"
                    : "ffx selftest boss-bars: --party not written");
            }

            if (!host.Game.RequestBattle(f, g, n))
            {
                Finish(false, $"RequestBattle({f},{g},{n}) refused: {host.Game.LastError}");
                yield break;
            }
            Debug.Log($"ffx selftest boss-bars: requested battle {f},{g},{n}");

            // Wait for battle command window
            double battleStart = Time.realtimeSinceStartupAsDouble;
            while (!(host.View.Current is { } s && s.World.Battle && BattleData.Shared.View.InBattle && s.Menus.BattleWindow != 0))
            {
                if (Time.realtimeSinceStartupAsDouble - battleStart > 60 || Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, "battle never reached command window");
                    yield break;
                }
                yield return null;
            }
            for (int i = 0; i < 30; i++) yield return null;

            bool expectBoss = _mode == "boss" || _mode == "classic" || _mode == "cost";
            bool expectFiends = _mode == "fiends";

            // Verify HUD elements appeared
            if (expectBoss)
            {
                if (!mods.HudView.TryGetGroupShown(ModId, "boss", out Rect bossRect, out float bossAlpha) || bossRect.width <= 1f || bossAlpha < 0.8f)
                {
                    Finish(false, $"boss group not shown (rect={bossRect}, alpha={bossAlpha:F2}, groups={mods.Host.HudGroups.Count})");
                    yield break;
                }
                string mainBladeId = _doPeers ? "peer_1_blade" : "boss_blade";
                if (!mods.HudView.TryGetBarState(ModId, mainBladeId, out float fill0, out float chip0, out int hp0, out int maxHp0, out bool hideFill0))
                {
                    Finish(false, $"{mainBladeId} bar missing");
                    yield break;
                }
                if (maxHp0 <= 0 || hp0 <= 0 || hideFill0)
                {
                    Finish(false, $"unexpected initial boss_blade state hp={hp0}/{maxHp0} fill={fill0:F2} hideFill={hideFill0}");
                    yield break;
                }

                // Verify priority suppression over encounters HP bar for the claimed boss battler
                int bossSlot = -1;
                foreach (var gr in mods.Host.HudGroups)
                    if (gr.ModId == ModId && gr.Id == "boss") { bossSlot = gr.OwnsBattler; break; }
                if (bossSlot >= 0)
                {
                    if (!mods.Host.Claims.AnyClaim(bossSlot, ModClaimKind.All, out string owner, out int prio) || owner != ModId)
                    {
                        Finish(false, $"boss slot {bossSlot} not claimed by boss-bars (owner={owner})");
                        yield break;
                    }
                    var encHp = mods.Window(EncountersId, "hp" + bossSlot);
                    if (encHp != null && !ModWindows.IsBarWindowSuppressed(mods.Host, encHp))
                    {
                        Finish(false, $"encounters hp{bossSlot} window was not suppressed by boss-bars claim");
                        yield break;
                    }
                }
                Debug.Log($"ffx selftest boss-bars: boss bar live hp={hp0}/{maxHp0} fill={fill0:F3} chip={chip0:F3} glass={(HudGlassBackdrop.Texture != null ? "yes" : "no")} groups={mods.HudView.ShownGroups} bars={mods.HudView.ShownBars} plates={mods.HudView.ShownPlates}");
            }
            else if (expectFiends)
            {
                if (mods.HudView.ShownPlates == 0)
                {
                    Finish(false, $"expected fiend plates, got ShownPlates=0 (HudPlates={mods.Host.HudPlates.Count})");
                    yield break;
                }
                Debug.Log($"ffx selftest boss-bars: fiend plates live shown={mods.HudView.ShownPlates}");
            }

            bool pureKillCost = _costSeconds > 0 && (_doKill || _doOverkill);

            // Capture main still (skip during pure kill/overkill cost benchmarks)
            if (!pureKillCost) yield return Shot(_shotTag);

            // Optional Sensor/Scan visibility check
            if (_doSensor)
            {
                mods.Host.SetModSettingValue(ModId, "hp_visibility", "sensor");
                for (int i = 0; i < 15; i++) yield return null;
                if (expectBoss)
                {
                    string checkBladeId = _doPeers ? "peer_1_blade" : "boss_blade";
                    if (!mods.HudView.TryGetBarState(ModId, checkBladeId, out _, out _, out _, out _, out bool hf) || !hf)
                    {
                        Finish(false, $"expected HideFill=true under Only with Sensor/Scan (got {hf})");
                        yield break;
                    }
                }
                yield return Shot(_shotTag + "-sensor");
                mods.Host.SetModSettingValue(ModId, "hp_visibility", "all");
                for (int i = 0; i < 15; i++) yield return null;
            }

            // Optional attack + 60 fps clip recording (verifies HP drop, chip trail, damage float in motion)
            if ((_doAttack || _clipSeconds > 0) && !_doKill && !_doOverkill)
            {
                int beforeHp = 0;
                string atkBladeId = _doPeers ? "peer_1_blade" : "boss_blade";
                if (expectBoss) mods.HudView.TryGetBarState(ModId, atkBladeId, out _, out _, out beforeHp, out _, out _);

                int clipDur = _clipSeconds > 0 ? _clipSeconds : 0;
                string clipDir = clipDur > 0 ? Path.Combine(_shots, _shotTag + "-clip") : null;
                var clip = clipDur > 0 ? new FrameClip() : null;
                Coroutine clipCo = null;
                if (clip != null) clipCo = StartCoroutine(clip.Record(clipDir, clipDur));

                if (_doAttack)
                {
                    // Confirm Attack -> Confirm Target
                    yield return new WaitForSecondsRealtime(0.4f);
                    host.TapUpdates(ConfirmKey, 1);
                    yield return new WaitForSecondsRealtime(0.45f);
                    host.TapUpdates(ConfirmKey, 1);

                    // Wait for damage to land and capture mid-chip shot
                    double hitDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
                    bool sawDrop = false;
                    while (Time.realtimeSinceStartupAsDouble < hitDeadline)
                    {
                        if (expectBoss && mods.HudView.TryGetBarState(ModId, atkBladeId, out float fNow, out float cNow, out int hpNow, out _, out _))
                        {
                            if (hpNow < beforeHp)
                            {
                                sawDrop = true;
                                Debug.Log($"ffx selftest boss-bars: attack hit! hp {beforeHp}->{hpNow} fill={fNow:F3} chip={cNow:F3}");
                                if (clip == null)
                                {
                                    // Let the damage float rise clear of the HP digits while the chip is still in its 0.60 s hold
                                    yield return new WaitForSecondsRealtime(0.28f);
                                    yield return Shot(_shotTag + "-hit");
                                }
                                break;
                            }
                        }
                        yield return null;
                    }
                    if (expectBoss && !sawDrop)
                    {
                        Debug.LogWarning("ffx selftest boss-bars: attack did not reduce boss HP within 10s (may have missed or been cutscene turn)");
                    }
                }

                if (clipCo != null)
                {
                    yield return clipCo;
                    Debug.Log($"ffx selftest boss-bars: clip {clipDir} frames={clip.Kept} median={clip.Median:F1}ms p95={clip.P95:F1}ms");
                }
            }

            // Optional kill / overkill live verification + 60 fps clip (or live animation cost when --boss-bars-cost is set)
            var costLines = new List<string>();
            if (_doKill || _doOverkill)
            {
                yield return CaptureKillOrOverkill(host, mods, expectBoss, _doOverkill, deadline, costLines);
                if (_finish) yield break;
            }

            // Optional multi-form phase progression (e.g. Yunalesca forms 1 -> 2 -> 3 Final Form via Supercharge + AutoBattle)
            if (_doPhases && expectBoss)
            {
                yield return CaptureBossPhases(host, mods, deadline);
            }

            // Optional A/B/A/B cost measurement (steady state; skipped if kill/overkill already ran its own benchmark)
            if (_costSeconds > 0 && !pureKillCost)
            {
                yield return MeasureCost(mods, Math.Max(3, _costSeconds), expectBoss, costLines);
                if (_finish) yield break;
            }

            Finish(true, $"{_mode} ok (classic={LiveLook.Classic}, groups={mods.HudView.ShownGroups}, bars={mods.HudView.ShownBars}, plates={mods.HudView.ShownPlates})"
                + (costLines.Count > 0 ? " | cost " + string.Join(" | ", costLines) : ""));
        }

        private IEnumerator CaptureBossPhases(GameHost host, ModRuntime mods, double deadline)
        {
            const int F2Supercharge = 0x3c;
            const int F4AutoBattle = 0x3e;
            int lastMax = 0;
            mods.HudView.TryGetBarState(ModId, "boss_blade", out _, out _, out _, out lastMax, out _);
            int stage = 1;
            int targetStages = 1;
            foreach (var b in mods.Host.HudBars)
                if (b.ModId == ModId && b.Id == "boss_blade") { targetStages = Math.Max(1, b.Stages); break; }

            // Lane B491: every frame of the capture is timed, and each phase change gets a "hitch" log line (HitchLine)
            using (var sampler = new CostSampler())
            {
                var frames = new HitchFrames();
                int watermarkAt = -1;
                int drawnAtStart = ModFontRegistry.WatermarkCharactersAddedOnDraw;
                while (stage < targetStages && Time.realtimeSinceStartupAsDouble < deadline - 15.0)
                {
                    host.Game.SetSpeed(8.0);
                    double nextTap = 0.0;
                    int nextMax = lastMax;
                    double phaseDeadline = Math.Min(deadline - 10.0, Time.realtimeSinceStartupAsDouble + 90.0);
                    while (Time.realtimeSinceStartupAsDouble < phaseDeadline)
                    {
                        var snap = host.View.Current;
                        if (snap != null && !snap.World.Battle) break;
                        if (mods.HudView.TryGetBarState(ModId, "boss_blade", out _, out _, out int hpCur, out int maxCur, out _)
                            && maxCur > lastMax && hpCur > 0)
                        {
                            nextMax = maxCur;
                            break;
                        }
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (snap != null && now >= nextTap)
                        {
                            nextTap = now + 0.45;
                            if (!snap.Boosters.Powerup) host.Tap(F2Supercharge);
                            else if (!snap.Boosters.AutoBattle) host.Tap(F4AutoBattle);
                            else SelfTestInput.TapIfIdle(host, ConfirmKey, 2);
                        }
                        yield return null;
                        NoteHitchFrame(sampler, frames, mods, ref watermarkAt);
                    }
                    if (nextMax <= lastMax)
                    {
                        Debug.LogWarning($"ffx selftest boss-bars: phase {stage + 1} did not trigger within timeout (lastMax={lastMax})");
                        break;
                    }
                    lastMax = nextMax;
                    stage++;
                    int stageAt = frames.Count;
                    // Turn off AutoBattle so the phase settles at a command window, then return to 1x speed
                    double settleEnd = Time.realtimeSinceStartupAsDouble + 30.0;
                    double offTap = 0.0;
                    while (Time.realtimeSinceStartupAsDouble < settleEnd)
                    {
                        var snap = host.View.Current;
                        if (snap == null || !snap.World.Battle) break;
                        if (snap.Boosters.AutoBattle)
                        {
                            double now = Time.realtimeSinceStartupAsDouble;
                            if (now >= offTap) { offTap = now + 0.5; host.Tap(F4AutoBattle); }
                        }
                        else if (snap.Menus.BattleWindow != 0)
                        {
                            break;
                        }
                        yield return null;
                        NoteHitchFrame(sampler, frames, mods, ref watermarkAt);
                    }
                    host.Game.SetSpeed(1.0);
                    // Let the 2.6 s phase refill climb finish so the full phase blade + gems + watermark show cleanly
                    int holdFrom = frames.Count;
                    for (double holdEnd = Time.realtimeSinceStartupAsDouble + 3.2; Time.realtimeSinceStartupAsDouble < holdEnd;)
                    {
                        yield return null;
                        NoteHitchFrame(sampler, frames, mods, ref watermarkAt);
                    }
                    mods.HudView.TryGetBarState(ModId, "boss_blade", out float pf, out float pc, out int php, out int pmax, out _);
                    Debug.Log($"ffx selftest boss-bars: phase {stage}/{targetStages} live hp={php}/{pmax} fill={pf:F3} chip={pc:F3} glass={(HudGlassBackdrop.Texture != null ? "yes" : "no")}");
                    Debug.Log(HitchLine(stage, targetStages, frames, stageAt, watermarkAt, holdFrom, drawnAtStart));
                    yield return Shot($"{_shotTag}-p{stage}");
                }
                host.Game.SetSpeed(1.0);
                if (host.View.Current is { } endSnap && endSnap.Boosters.AutoBattle) host.Tap(F4AutoBattle);
            }
        }

        private const string WatermarkText = "FINAL FORM"; // the bundled boss-bars mod's watermark text (main.lua)

        /// <summary>Lane B491: times the frame that just ended and notes the first frame the FINAL FORM watermark is drawn.</summary>
        private static void NoteHitchFrame(CostSampler sampler, HitchFrames frames, ModRuntime mods, ref int watermarkAt)
        {
            if (frames.Count == 0) HoldMainThread(BossBarsHitchLine.LagHoldMs);
            sampler.Sample(frames);
            if (watermarkAt < 0 && mods.HudView.TryGetActiveWatermarkCopiesForTest(WatermarkText, out _))
                watermarkAt = frames.Count - 1;
        }

        private static void HoldMainThread(double ms)
        {
            double end = Time.realtimeSinceStartupAsDouble + ms / 1000.0;
            while (Time.realtimeSinceStartupAsDouble < end) { }
        }

        /// <summary>
        /// Lane B491: one log line naming the two slowest frames since a phase change (main-thread work, render thread,
        /// GPU and the gap between frames), each by its offset in frames from the change, next to the frame on which the
        /// FINAL FORM watermark was placed; then ten frames from that one with its work, gap and bytes, where a shader
        /// compiled or a filter first drawn shows as slow frames; then mean, p95, p99 and median of the settled hold. It
        /// measures the watermark's first-use hitch (review B491: a boot warm-up of the filter shaders' no-keyword variants
        /// did not change it, so it was removed; B494 measured the cause, the font's glyphs and the label's first layout
        /// and draw, and the HUD view now pays both frames earlier).
        /// <paramref name="stageAt"/> is the first frame after the change, <paramref name="watermarkAt"/> the first row
        /// that shows the watermark (-1: never), <paramref name="holdFrom"/> the first frame of the settled 1x hold and
        /// <paramref name="drawnAtStart"/> how many glyphs watermark draws had added when the capture began.
        /// Lane B494: the recorders are read shifted by their measured delay, which the line states; the frame the word
        /// was placed on is the one before the first row that shows it.
        /// </summary>
        private static string HitchLine(int stage, int targetStages, HitchFrames frames, int stageAt, int watermarkAt, int holdFrom,
            int drawnAtStart)
        {
            var ci = CultureInfo.InvariantCulture;
            int lag = BossBarsHitchLine.RecorderLag(frames.Work);
            var work = BossBarsHitchLine.ShiftedRows(frames.Work, lag);
            var render = BossBarsHitchLine.ShiftedRows(frames.Render, lag);
            var gpu = BossBarsHitchLine.ShiftedRows(frames.Gpu, lag);
            var sb = new System.Text.StringBuilder(640);
            sb.Append("ffx selftest boss-bars: hitch phase ").Append(stage.ToString(ci)).Append('/').Append(targetStages.ToString(ci))
                .Append(": ").Append((frames.Count - stageAt).ToString(ci)).Append(" frames since the change; FINAL FORM watermark placed ");
            int placedAt = watermarkAt - 1; // the HUD draws in LateUpdate; the capture's first row that shows the word is the next frame's
            int wm = placedAt - stageAt;
            sb.Append(watermarkAt < 0 ? "never" : wm >= 0 ? "+" + wm.ToString(ci) : "before it");
            sb.Append("; frame-time recorders lag ").Append(lag < 0 ? "not measured (rows read as they are)" : lag.ToString(ci) + " frames (read shifted)");
            AppendWorst(sb, "main work", work, stageAt);
            AppendWorst(sb, "render", render, stageAt);
            AppendWorst(sb, "gpu", gpu, stageAt);
            AppendWorst(sb, "gap", frames.Gap, stageAt + 1); // a gap row is the length of the frame before it
            AppendWatermarkFrames(sb, work, render, gpu, frames, placedAt);
            sb.Append("; watermark glyphs added by draws since the capture began ")
                .Append((ModFontRegistry.WatermarkCharactersAddedOnDraw - drawnAtStart).ToString(ci));
            sb.Append("; from +").Append((holdFrom - stageAt).ToString(ci)).Append(" (settled 1x hold):");
            AppendStats(sb, "main work", work, holdFrom);
            AppendStats(sb, "render", render, holdFrom);
            AppendStats(sb, "gpu", gpu, holdFrom);
            AppendStats(sb, "gap", frames.Gap, holdFrom + 1);
            return sb.ToString();
        }

        private static void AppendWorst(System.Text.StringBuilder sb, string name, List<double> values, int from)
        {
            int first = -1, second = -1;
            for (int i = from; i < values.Count; i++)
            {
                double v = values[i];
                if (v < 0) continue;
                if (first < 0 || v > values[first]) { second = first; first = i; }
                else if (second < 0 || v > values[second]) second = i;
            }
            sb.Append("; worst ").Append(name).Append(' ');
            if (first < 0) { sb.Append("n/a"); return; }
            sb.Append('+').Append((first - from).ToString(CultureInfo.InvariantCulture)).Append('=').Append(values[first].ToString("F1", CultureInfo.InvariantCulture));
            if (second >= 0)
                sb.Append(", +").Append((second - from).ToString(CultureInfo.InvariantCulture)).Append('=').Append(values[second].ToString("F1", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Lane B491: ten frames from the one the FINAL FORM watermark was placed on (where its blur filter first
        /// draws), each with its main work, its gap and its bytes (<see cref="BossBarsHitchLine.PlacedFrames"/>); the
        /// worst render thread and GPU time among them; and the worst main work of the next 52 frames for contrast.
        /// </summary>
        private static void AppendWatermarkFrames(System.Text.StringBuilder sb, List<double> work, List<double> render, List<double> gpu,
            HitchFrames frames, int placedAt)
        {
            const int count = 10, later = 52;
            if (placedAt < 0 || placedAt >= frames.Count) return;
            sb.Append("; watermark frames (the word placed on +0): ")
                .Append(BossBarsHitchLine.PlacedFrames(work, frames.Gap, frames.Alloc, placedAt, count));
            AppendMax(sb, "in those frames worst render", render, placedAt, count);
            AppendMax(sb, "in those frames worst gpu", gpu, placedAt, count);
            AppendMax(sb, "worst main work of the next " + later.ToString(CultureInfo.InvariantCulture) + " frames", work,
                placedAt + count, later);
        }

        private static void AppendMax(System.Text.StringBuilder sb, string name, List<double> values, int from, int count)
        {
            double worst = -1;
            for (int i = from; i < from + count && i < values.Count; i++)
                if (values[i] > worst) worst = values[i];
            sb.Append("; ").Append(name).Append(' ').Append(MsText(worst, "F1"));
        }

        /// <summary>
        /// Lane B491: mean, p95, p99 and median of one recorder from a frame on (a thread's work first; the gap between
        /// frames is cited beside it). A frame a recorder gave nothing for (-1) is left out.
        /// </summary>
        private static void AppendStats(System.Text.StringBuilder sb, string name, List<double> values, int from)
        {
            var tail = new List<double>(values.Count - from);
            double sum = 0;
            for (int i = from; i < values.Count; i++)
                if (values[i] >= 0) { tail.Add(values[i]); sum += values[i]; }
            sb.Append("; ").Append(name).Append(' ');
            if (tail.Count == 0) { sb.Append("n/a"); return; }
            tail.Sort();
            sb.Append("mean ").Append(MsText(sum / tail.Count, "F2"))
                .Append(" p95 ").Append(MsText(tail[Math.Min(tail.Count - 1, (int)(tail.Count * 0.95))], "F2"))
                .Append(" p99 ").Append(MsText(tail[Math.Min(tail.Count - 1, (int)(tail.Count * 0.99))], "F2"))
                .Append(" (median ").Append(MsText(tail[tail.Count / 2], "F2")).Append(')');
        }

        private static string MsText(double ms, string format) => ms < 0 ? "n/a" : ms.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>
        /// Lane B491: one row per frame of the phase capture (main-thread work, its present
        /// waits, render thread, GPU, the gap between frames, the bytes allocated and the collections; -1 where a
        /// recorder gave nothing), so the slowest frames can be named against the frame on which the
        /// FINAL FORM watermark was first drawn.
        /// </summary>
        private sealed class HitchFrames
        {
            internal readonly List<double> Work = new List<double>(4096);
            internal readonly List<double> Render = new List<double>(4096);
            internal readonly List<double> Gpu = new List<double>(4096);
            internal readonly List<double> Gap = new List<double>(4096);
            internal readonly List<double> Wait = new List<double>(4096);
            internal readonly List<double> GfxWait = new List<double>(4096);
            internal readonly List<double> Alloc = new List<double>(4096); // managed bytes allocated in the frame (-1: not measured)
            internal readonly List<double> Gc = new List<double>(4096); // collections during the frame; the count stays 0 in this player, which does not rule one out

            internal int Count => Gap.Count;

            internal void Add(ProfilerRecorder main, ProfilerRecorder wait, ProfilerRecorder gfxWait, ProfilerRecorder render,
                ProfilerRecorder gpu, long allocBytes, int collections)
            {
                double m = Ms(main), w = Ms(wait), x = Ms(gfxWait);
                double r = Ms(render);
                double g = Ms(gpu);
                Work.Add(m > 0 ? Math.Max(0, m - Math.Max(Math.Max(w, 0), Math.Max(x, 0))) : -1);
                Wait.Add(w > 0 ? w : -1);
                GfxWait.Add(x > 0 ? x : -1);
                Render.Add(r > 0 ? r : -1);
                Gpu.Add(g > 0 ? g : -1);
                Gap.Add(Time.unscaledDeltaTime * 1000.0);
                Alloc.Add(allocBytes);
                Gc.Add(collections);
            }
        }

        /// <summary>Lane B491: the frame-time recorders of <see cref="MeasureCost"/>, held for a whole capture.</summary>
        private sealed class CostSampler : IDisposable
        {
            private readonly ProfilerRecorder _main = Recorder("CPU Main Thread Frame Time");
            private readonly ProfilerRecorder _wait = Recorder("CPU Main Thread Present Wait Time");
            private readonly ProfilerRecorder _gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            private readonly ProfilerRecorder _render = Recorder("CPU Render Thread Frame Time");
            private readonly ProfilerRecorder _gpu = Recorder("GPU Frame Time");

            private long _allocLast = -1;
            private bool _allocKnown = AllocCounter.Available;
            private int _collectionsSeen = System.GC.CollectionCount(0);

            internal void Sample(HitchFrames frames)
            {
                long alloc = -1;
                if (_allocKnown)
                {
                    long now = AllocCounter.TotalBytes();
                    if (now >= _allocLast) { alloc = _allocLast < 0 ? 0 : now - _allocLast; _allocLast = now; }
                    else _allocKnown = false;
                }
                int collections = System.GC.CollectionCount(0);
                int collected = Math.Max(0, collections - _collectionsSeen);
                _collectionsSeen = collections;
                frames.Add(_main, _wait, _gfxWait, _render, _gpu, alloc, collected);
            }

            public void Dispose()
            {
                if (_main.Valid) _main.Dispose();
                if (_wait.Valid) _wait.Dispose();
                if (_gfxWait.Valid) _gfxWait.Dispose();
                if (_render.Valid) _render.Dispose();
                if (_gpu.Valid) _gpu.Dispose();
            }
        }

        private sealed class CostBucket
        {
            internal readonly List<double> Gap = new List<double>(4096);
            internal readonly List<double> Work = new List<double>(4096);
            internal readonly List<double> Render = new List<double>(4096);
            internal readonly List<double> Gpu = new List<double>(4096);
            internal readonly List<double> ModMs = new List<double>(4096);
            internal readonly List<double> ModBytes = new List<double>(4096);
            internal readonly List<double> GcBytes = new List<double>(4096);

            internal void Add(double gapMs, double workMs, double renderMs, double gpuMs, double modMs, long modB, long gcB)
            {
                Gap.Add(gapMs);
                if (workMs >= 0) Work.Add(workMs);
                if (renderMs > 0) Render.Add(renderMs);
                if (gpuMs > 0) Gpu.Add(gpuMs);
                ModMs.Add(modMs);
                if (modB >= 0) ModBytes.Add(modB);
                if (gcB >= 0) GcBytes.Add(gcB);
            }

            internal string Format(string name, ModRuntime mods, bool gcKnown) =>
                $"{name} (frames {Gap.Count}, groups {mods.HudView.ShownGroups}, plates {mods.HudView.ShownPlates}): "
                + $"mods {Stat(ModMs, "ms")}, mods alloc {Stat(ModBytes, "B")}, "
                + (gcKnown ? $"frame GC alloc {Stat(GcBytes, "B")}" : AllocCounter.NotMeasurable)
                + $", mainWork {Stat(Work, "ms")}, render {Stat(Render, "ms")}, gpu {Stat(Gpu, "ms")}; gap {Stat(Gap, "ms")} "
                + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
        }

        private IEnumerator CaptureKillOrOverkill(GameHost host, ModRuntime mods, bool expectBoss, bool wantOverkill, double deadline, List<string> costLines)
        {
            const int F2Supercharge = 0x3c;
            const int F4AutoBattle = 0x3e;
            string bladeId = _doPeers ? "peer_1_blade" : "boss_blade";
            bool benchCost = _costSeconds > 0;

            ProfilerRecorder main = default, wait = default, gfxWait = default, render = default, gpu = default;
            CostBucket preBucket = null, animBucket = null, peakBucket = null, burnBucket = null;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();

            if (benchCost)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                main = Recorder("CPU Main Thread Frame Time");
                wait = Recorder("CPU Main Thread Present Wait Time");
                gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
                render = Recorder("CPU Render Thread Frame Time");
                gpu = Recorder("GPU Frame Time");
                preBucket = new CostBucket();
                animBucket = new CostBucket();
                peakBucket = new CostBucket();
                burnBucket = new CostBucket();
            }

            try
            {
                if (benchCost)
                {
                    double warmEnd = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;
                    gcLast = AllocCounter.TotalBytes();
                    double baseEnd = Time.realtimeSinceStartupAsDouble + Math.Max(3, _costSeconds);
                    while (Time.realtimeSinceStartupAsDouble < baseEnd)
                    {
                        yield return null;
                        SampleCostFrame(mods, main, wait, gfxWait, render, gpu, ref gcKnown, ref gcLast, preBucket);
                    }
                    string preLine = preBucket.Format("pre-overkill", mods, gcKnown);
                    costLines.Add(preLine);
                    Debug.Log("ffx selftest boss-bars: cost " + preLine);
                }

                if (wantOverkill)
                {
                    // Turn on Supercharge (F2) so the attack hits for 9,999 -> guaranteed overkill on bosses and fiends
                    if (host.View.Current is { } s0 && !s0.Boosters.Powerup)
                    {
                        host.Tap(F2Supercharge);
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                }
                else if (expectBoss)
                {
                    // Chip the boss down under AutoBattle at x8 until HP <= 220 so the finishing blow is a plain kill (non-overkill)
                    mods.HudView.TryGetBarState(ModId, bladeId, out _, out _, out int hpStart, out _, out _);
                    if (hpStart > 220)
                    {
                        host.Game.SetSpeed(8.0);
                        double nextTap = 0.0;
                        double chipDeadline = Math.Min(deadline - 20.0, Time.realtimeSinceStartupAsDouble + 75.0);
                        while (Time.realtimeSinceStartupAsDouble < chipDeadline)
                        {
                            var snap = host.View.Current;
                            if (snap == null || !snap.World.Battle) break;
                            if (mods.HudView.TryGetBarState(ModId, bladeId, out _, out _, out int hpCur, out _, out _) && hpCur <= 220)
                                break;
                            double now = Time.realtimeSinceStartupAsDouble;
                            if (now >= nextTap)
                            {
                                nextTap = now + 0.45;
                                if (!snap.Boosters.AutoBattle) host.Tap(F4AutoBattle);
                                else SelfTestInput.TapIfIdle(host, ConfirmKey, 2);
                            }
                            yield return null;
                        }
                        // Turn off AutoBattle and return to 1x speed at the next command window
                        double offEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                        double offTap = 0.0;
                        while (Time.realtimeSinceStartupAsDouble < offEnd)
                        {
                            var snap = host.View.Current;
                            if (snap == null || !snap.World.Battle) break;
                            if (snap.Boosters.AutoBattle)
                            {
                                double now = Time.realtimeSinceStartupAsDouble;
                                if (now >= offTap) { offTap = now + 0.45; host.Tap(F4AutoBattle); }
                            }
                            else if (snap.Menus.BattleWindow != 0) break;
                            yield return null;
                        }
                        host.Game.SetSpeed(1.0);
                        yield return new WaitForSecondsRealtime(0.4f);
                    }
                }

                // Record clip only when not benchmarking GPU/main cost (AsyncGPUReadback distorts frame times)
                int clipDur = benchCost ? 0 : (_clipSeconds > 0 ? _clipSeconds : (wantOverkill ? 8 : 5));
                string clipDir = clipDur > 0 ? Path.Combine(_shots, _shotTag + (wantOverkill ? "-overkill-clip" : "-kill-clip")) : null;
                var clip = clipDur > 0 ? new FrameClip() : null;
                Coroutine clipCo = clip != null ? StartCoroutine(clip.Record(clipDir, clipDur)) : null;

                bool sawFloat = false;
                ModHudFloatKind expectedKind = wantOverkill ? ModHudFloatKind.Overkill : ModHudFloatKind.Kill;
                HudFloatSample seenSample = default;
                double killSeenAt = -1.0;
                bool shotPeak = false, shotBurn = false;
                double actDeadline = Math.Min(deadline - 5.0, Time.realtimeSinceStartupAsDouble + Math.Max(14.0, clipDur + 6.0));
                double nextAttackAt = Time.realtimeSinceStartupAsDouble + 0.25;
                bool confirmedAttack = false;

                while (Time.realtimeSinceStartupAsDouble < actDeadline)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    double animNow = mods.HudView.AnimNow;
                    if (!sawFloat && mods.HudView.TryFindLiveFloat(ModId, animNow, out var sample, expectedKind))
                    {
                        sawFloat = true;
                        seenSample = sample;
                        killSeenAt = now;
                        gcLast = AllocCounter.TotalBytes();
                        Debug.Log($"ffx selftest boss-bars: observed {sample.Kind} float value={sample.Value} style={sample.OverkillStyle} scale={sample.BaseScale:F2} kt={sample.Kt:F3}s liveFloats={mods.HudView.LiveFloatCount(animNow)}");
                    }
                    if (sawFloat)
                    {
                        double elapsed = now - killSeenAt;
                        if (benchCost)
                        {
                            if (elapsed <= 3.42)
                            {
                                SampleCostFrame(mods, main, wait, gfxWait, render, gpu, ref gcKnown, ref gcLast, animBucket);
                                if (elapsed <= 1.0)
                                    CopyLastSample(animBucket, peakBucket);
                                if (elapsed >= 2.58)
                                    CopyLastSample(animBucket, burnBucket);
                            }
                            if (elapsed >= 3.45) break;
                        }
                        else
                        {
                            if (!shotPeak && elapsed >= (wantOverkill ? 0.30 : 0.22))
                            {
                                shotPeak = true;
                                if (mods.HudView.TryFindLiveFloat(ModId, animNow, out var peakSample, expectedKind))
                                {
                                    seenSample = peakSample;
                                    Debug.Log($"ffx selftest boss-bars: peak {peakSample.Kind} float value={peakSample.Value} style={peakSample.OverkillStyle} scale={peakSample.BaseScale:F2} kt={peakSample.Kt:F3}s liveFloats={mods.HudView.LiveFloatCount(animNow)}");
                                }
                                yield return Shot(_shotTag + (wantOverkill ? "-ov-peak" : "-kill-peak"));
                            }
                            if (wantOverkill && !shotBurn && elapsed >= 2.85)
                            {
                                shotBurn = true;
                                yield return Shot(_shotTag + "-ov-burn");
                            }
                            if (elapsed >= (wantOverkill ? 3.8 : 1.6)) break;
                        }
                    }
                    else if (host.View.Current is { } s && s.World.Battle && s.Menus.BattleWindow != 0 && now >= nextAttackAt)
                    {
                        host.TapUpdates(ConfirmKey, 1);
                        if (!confirmedAttack) { confirmedAttack = true; nextAttackAt = now + 0.35; }
                        else { confirmedAttack = false; nextAttackAt = now + 1.8; }
                    }
                    yield return null;
                }

                if (clipCo != null)
                {
                    yield return clipCo;
                    Debug.Log($"ffx selftest boss-bars: clip {clipDir} frames={clip.Kept} median={clip.Median:F1}ms p95={clip.P95:F1}ms");
                }

                if (benchCost && sawFloat)
                {
                    foreach (var (lbl, b) in new[] { ("overkill-anim", animBucket), ("overkill-peak", peakBucket), ("overkill-burn", burnBucket) })
                    {
                        string line = b.Format(lbl, mods, gcKnown);
                        costLines.Add(line);
                        Debug.Log("ffx selftest boss-bars: cost " + line);
                    }
                }

                if (!sawFloat)
                {
                    double animNow = mods.HudView.AnimNow;
                    Finish(false, $"expected {expectedKind} float never appeared (liveFloats={mods.HudView.LiveFloatCount(animNow)}, detached={mods.HudView.DetachedFloatCount(animNow)})");
                    yield break;
                }
                Debug.Log($"ffx selftest boss-bars: {(wantOverkill ? "overkill" : "kill")} verified ({seenSample.Kind} -{seenSample.Value})");
            }
            finally
            {
                if (benchCost)
                {
                    if (main.Valid) main.Dispose();
                    if (wait.Valid) wait.Dispose();
                    if (gfxWait.Valid) gfxWait.Dispose();
                    if (render.Valid) render.Dispose();
                    if (gpu.Valid) gpu.Dispose();
                    Application.targetFrameRate = 60;
                }
            }
        }

        private static void SampleCostFrame(ModRuntime mods, ProfilerRecorder main, ProfilerRecorder wait, ProfilerRecorder gfxWait,
            ProfilerRecorder render, ProfilerRecorder gpu, ref bool gcKnown, ref long gcLast, CostBucket dst)
        {
            double gapMs = Time.unscaledDeltaTime * 1000.0;
            double m = Ms(main);
            double workMs = m > 0 ? Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))) : -1;
            double r = Ms(render);
            double gg = Ms(gpu);
            double modMs = mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency;
            long modB = mods.LastFrameBytes;
            long gcB = -1;
            if (gcKnown)
            {
                long gcNow = AllocCounter.TotalBytes();
                if (gcNow >= gcLast) { gcB = gcNow - gcLast; gcLast = gcNow; }
                else gcKnown = false;
            }
            dst.Add(gapMs, workMs, r, gg, modMs, modB, gcB);
        }

        private static void CopyLastSample(CostBucket src, CostBucket dst)
        {
            if (src.Gap.Count > 0) dst.Gap.Add(src.Gap[src.Gap.Count - 1]);
            if (src.Work.Count > 0) dst.Work.Add(src.Work[src.Work.Count - 1]);
            if (src.Render.Count > 0) dst.Render.Add(src.Render[src.Render.Count - 1]);
            if (src.Gpu.Count > 0) dst.Gpu.Add(src.Gpu[src.Gpu.Count - 1]);
            if (src.ModMs.Count > 0) dst.ModMs.Add(src.ModMs[src.ModMs.Count - 1]);
            if (src.ModBytes.Count > 0) dst.ModBytes.Add(src.ModBytes[src.ModBytes.Count - 1]);
            if (src.GcBytes.Count > 0) dst.GcBytes.Add(src.GcBytes[src.GcBytes.Count - 1]);
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, bool expectBoss, List<string> lines)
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
                    mods.Host.SetEnabled(ModId, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    bool running = mods.Host.Find(ModId) is { Running: true };
                    if (on != running) { Finish(false, $"cost {name}: boss-bars running={running}"); yield break; }
                    if (on && expectBoss && mods.HudView.ShownGroups == 0)
                    {
                        Finish(false, $"cost {name}: boss-bars active but ShownGroups=0");
                        yield break;
                    }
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
                    string line = $"{name} (frames {gap.Count}, groups {mods.HudView.ShownGroups}, plates {mods.HudView.ShownPlates}): "
                        + $"mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    lines.Add(line);
                    Debug.Log("ffx selftest boss-bars: cost " + line);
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
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.99))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, CultureInfo.InvariantCulture)}";
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-boss-bars: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>
        /// Captures consecutive 60 fps frames via AsyncGPUReadback into DIR/0000.jpg... for ffmpeg -framerate 60.
        /// Lane B412: shared with the capture-helper check, and <see cref="Times"/> says when each frame was taken.
        /// </summary>
        internal sealed class FrameClip
        {
            private readonly ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _queue = new ConcurrentQueue<(string, byte[], int, int)>();
            private int _pending;
            private volatile bool _stop;
            internal int Kept;
            internal double Median, P95;
            /// <summary>The end of the frame of each kept frame (<c>Time.realtimeSinceStartupAsDouble</c>), in the frames' order.</summary>
            internal readonly List<double> Times = new List<double>();

            internal IEnumerator Record(string dir, int seconds)
            {
                Directory.CreateDirectory(dir);
                _stop = false;
                int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                var writer = new Thread(() =>
                {
                    while (true)
                    {
                        while (_queue.TryDequeue(out var p))
                        {
                            var bytes = ImageConversion.EncodeArrayToJPG(p.Data,
                                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                                (uint)p.W, (uint)p.H, 0, 92);
                            File.WriteAllBytes(p.Path, bytes);
                            Interlocked.Decrement(ref _pending);
                        }
                        if (_stop) break;
                        Thread.Sleep(5);
                    }
                }) { IsBackground = true };
                writer.Start();

                RenderTexture rt = null, scaled = null;
                int kept = 0;
                var gaps = new List<double>();
                double start = Time.realtimeSinceStartupAsDouble;
                try
                {
                    while (Time.realtimeSinceStartupAsDouble - start < seconds)
                    {
                        yield return new WaitForEndOfFrame();
                        gaps.Add(Time.unscaledDeltaTime * 1000.0);
                        Times.Add(Time.realtimeSinceStartupAsDouble);
                        int w = Screen.width, h = Screen.height;
                        int tw = Mathf.Min(w, 1280);
                        int th = Mathf.Max(2, (int)Math.Round(h * (tw / (double)w)));
                        tw &= ~1; th &= ~1;
                        if (rt == null || rt.width != w || rt.height != h)
                        {
                            if (rt != null) { rt.Release(); Destroy(rt); }
                            if (scaled != null) { scaled.Release(); Destroy(scaled); }
                            rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                            scaled = new RenderTexture(tw, th, 0, RenderTextureFormat.ARGB32);
                        }
                        ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                        Graphics.Blit(rt, scaled);
                        string path = Path.Combine(dir, $"{kept:0000}.jpg");
                        int sw = scaled.width, sh = scaled.height;
                        Interlocked.Increment(ref _pending);
                        AsyncGPUReadback.Request(scaled, 0, TextureFormat.RGBA32, r =>
                        {
                            if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                            var data = r.GetData<byte>().ToArray();
                            if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, sw * 4, sh);
                            _queue.Enqueue((path, data, sw, sh));
                        });
                        kept++;
                    }
                    double waitUntil = Time.realtimeSinceStartupAsDouble + 25.0;
                    while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) yield return null;
                }
                finally
                {
                    _stop = true;
                    writer.Join(5000);
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    if (scaled != null) { scaled.Release(); Destroy(scaled); }
                    Application.targetFrameRate = wasRate;
                    QualitySettings.vSyncCount = wasVsync;
                }
                gaps.Sort();
                Kept = kept;
                Median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
                P95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * 0.95)] : 0;
            }

            private static void FlipRows(byte[] data, int stride, int rows)
            {
                var row = new byte[stride];
                for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
                {
                    Buffer.BlockCopy(data, top * stride, row, 0, stride);
                    Buffer.BlockCopy(data, bottom * stride, data, top * stride, stride);
                    Buffer.BlockCopy(row, 0, data, bottom * stride, stride);
                }
            }
        }
    }
}
