// FFXU (lane B419, mimic-look): live verification for Omega Ruins Mimics (m251/m252/m253/m256)
// and graphicAddMeshMatrix / off-world cluster rendering in both Remastered and Classic looks.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B419 live self-test:
    /// <c>--selftest-mimic-look --devsave=110 [--battle=88,0,12] [--mimic-out=mimic-shots] [--mimic-tag=m251]</c>.
    /// Enters an Omega Ruins chest+Mimic battle, uses Rikku's Steal (or Mug) on the Treasure Chest
    /// (<c>m211</c>) to reveal the Mimic (<c>m251</c>/<c>m252</c>/<c>m253</c>/<c>m256</c>), waits for the
    /// Mimic to settle into its idle stance, freezes, verifies off-world suppression and
    /// <see cref="MeshMatrixDraws"/> renderer/bounds counts, and captures before/after stills in both
    /// Remastered and Classic looks at both the battle camera and a close-up camera.
    /// </summary>
    [DefaultExecutionOrder(1105)]
    internal sealed class MimicLookSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;

        private const int Confirm = 0x1c;
        private const int Cancel = 0x2d;
        private const int Triangle = 0x2f; // Defend / skip turn
        private const int Left = 0xcb;
        private const int Right = 0xcd;
        private const int Down = 0xd0;

        private const int BattlerRikku = 6;
        private const int BattlerMonsterBase = 20; // 0x14 = first monster, 0x15 = Treasure Chest in omeg00_13..16

        private string _battleArg = "88,0,12";
        private string _outDir = "mimic-shots";
        private string _tag = "m251";
        private double _deadline;
        private bool _done;
        private string _lastMenuLog = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-mimic-look")) return;
            var go = new GameObject("Mimic look self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<MimicLookSelfTest>();
            t._battleArg = GameSettings.Arg("battle") ?? "88,0,12";
            t._outDir = GameSettings.Arg("mimic-out") ?? "mimic-shots";
            t._tag = GameSettings.Arg("mimic-tag") ?? "m251";
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            if (StateView3D.Instance != null)
            {
                StateView3D.Instance.CloseUp = null;
                StateView3D.Instance.DisableMeshMatrices = false;
            }
            GameStateView.Frozen = false;
            if (GameHost.Instance != null) GameHost.Instance.HoldPause(this, false);
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        private static void HideDebugOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private IEnumerator CapturePng(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
        }

        private static string ResolvePath(string raw) =>
            Path.IsPathRooted(raw) ? raw : Path.GetFullPath(Path.Combine(Paths.Data, raw));

        private static bool IsMimicModel(string? model) =>
            model == "m251" || model == "m252" || model == "m253" || model == "m256";

        private static Actor? FindMimic(Snapshot s)
        {
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (IsMimicModel(a.Model)) return a;
            }
            return null;
        }

        private static int FindChestBattler(Snapshot s)
        {
            // In omeg00_13..16, monsters are: 20=Zaurus (m239), 21=Chest (m211), 22=Mimic (m251/2/3/6).
            // Confirm dynamically by finding an alive monster battler at index >= 21 (the chest), defaulting to 21.
            for (int i = 0; i < s.Battlers.Count; i++)
            {
                var b = s.Battlers[i];
                if (b.Index == BattlerMonsterBase + 1 && b.Exists && !b.Dead) return b.Index;
            }
            return BattlerMonsterBase + 1;
        }

        private static int RowIndex(Menus m, BattleData data, string wanted)
        {
            if (data.Text is not { } text) return -1;
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                string label = text.Kernel(id);
                if (string.Equals(label, wanted, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            HideDebugOverlays();

            // 1. Wait for devsave field room to settle.
            double settleFrom = -1;
            while (!Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                bool ready = s != null && !host.StartupPackPending
                    && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap
                    && MapPrefetch.IsMapLevel(s.World.Level)
                    && world.MapLevel == s.World.Level
                    && !s.World.MapChange && !s.World.SceneLoading && !world.LoadHolding
                    && world.ModelsPending == 0;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom >= 1.2) break;
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for field settle"); yield break; }

            // 2. Request the Omega Ruins Mimic battle.
            var bp = _battleArg.Split(',');
            if (bp.Length != 3 || !int.TryParse(bp[0], out int field) || !int.TryParse(bp[1], out int group) || !int.TryParse(bp[2], out int form))
            {
                Finish(false, $"bad --battle={_battleArg}");
                yield break;
            }
            if (!host.Game!.RequestBattle(field, group, form))
            {
                Finish(false, $"RequestBattle({_battleArg}) failed: {host.Game.LastError}");
                yield break;
            }

            double bSettle = -1;
            while (!Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                bool bReady = s != null && s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
                    && !world.LoadHolding && world.MapLevel == s.World.Level && world.ModelsPending == 0;
                if (bReady && bSettle < 0) bSettle = Time.realtimeSinceStartupAsDouble;
                if (!bReady) bSettle = -1;
                if (bSettle >= 0 && Time.realtimeSinceStartupAsDouble - bSettle >= 1.5) break;
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for battle settle"); yield break; }

            // 3. Drive turns until Rikku steals from the Treasure Chest and the Mimic appears and settles.
            double revealSince = -1;
            double nextActionTime = 0;
            uint lastTapUpdate = 0;
            bool stoleTriggered = false;
            Actor? mimic = null;

            while (!Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                if (s == null || !s.World.Battle) { yield return null; continue; }

                double now = Time.realtimeSinceStartupAsDouble;
                var data = BattleData.Shared;
                bool acting = data.View.ActingActor != BattleView.NoActor;

                mimic = FindMimic(s);
                if (mimic != null && GameStateView.Drawn(mimic)
                    && world.MeshMatrices.TryGetSlotBounds(mimic.Slot, out _, out int mmCount) && mmCount >= 16)
                {
                    if (revealSince < 0)
                    {
                        revealSince = now;
                        Debug.Log(FormattableString.Invariant(
                            $"ffx mimic-look: Mimic {mimic.Model} slot={mimic.Slot} revealed at update {s.Update}, mmCount={mmCount}, offWorld={world.MeshMatrices.IsOffWorld(mimic.Slot)}"));
                    }
                    // Wait until Steal/reveal animation finishes and the Mimic is standing idle for >= 1.2 s.
                    if (!acting && now - revealSince >= 2.0) break;
                    yield return null;
                    continue;
                }

                if (acting || now < nextActionTime || unchecked(s.Update - lastTapUpdate) < 8)
                {
                    yield return null;
                    continue;
                }

                var m = s.Menus;
                if (m.BattleWindow == 0)
                {
                    yield return null;
                    continue;
                }

                if (m.BattleTarget.Open)
                {
                    int chestBattler = FindChestBattler(s);
                    string logKey = $"tgt/{m.BattleCharacter}/{m.BattleTarget.Side}/{m.BattleTarget.Character}/{m.BattleTarget.Cursor}/{m.BattleTarget.Count}";
                    if (logKey != _lastMenuLog)
                    {
                        _lastMenuLog = logKey;
                        Debug.Log($"ffx mimic-look: target menu {logKey} (want chest={chestBattler})");
                    }
                    int key;
                    if (m.BattleTarget.Side != 1 && m.BattleTarget.Switchable)
                        key = Right;
                    else if (m.BattleTarget.Character != chestBattler && m.BattleTarget.Count > 1)
                        key = Down;
                    else
                    {
                        key = Confirm;
                        stoleTriggered = true;
                    }
                    if (SelfTestInput.TapIfIdle(host, key, 1))
                    {
                        lastTapUpdate = s.Update;
                        nextActionTime = now + 0.35;
                    }
                    yield return null;
                    continue;
                }

                if (m.BattleIds.Length < 2)
                {
                    yield return null;
                    continue;
                }

                string menuKey = $"menu/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleIds.Length}";
                if (menuKey != _lastMenuLog)
                {
                    _lastMenuLog = menuKey;
                    Debug.Log($"ffx mimic-look: {menuKey}");
                }

                // Non-Rikku party members defend (Triangle) so we don't accidentally destroy the chest or kill Zaurus.
                if (m.BattleCharacter != BattlerRikku)
                {
                    int key = m.BattleDepth > 0 ? Cancel : Triangle;
                    if (SelfTestInput.TapIfIdle(host, key, 1))
                    {
                        lastTapUpdate = s.Update;
                        nextActionTime = now + 0.4;
                    }
                    yield return null;
                    continue;
                }

                if (m.BattleDepth == 0)
                {
                    int special = RowIndex(m, data, "Special");
                    if (special < 0)
                    {
                        Finish(false, $"Rikku has no Special menu row (ids={BitConverter.ToString(m.BattleIds)})");
                        yield break;
                    }
                    int key = m.BattleCursor == special
                        ? Confirm
                        : CommandList.Step(m.BattleCursor, special, 1, m.BattleIds.Length / 2);
                    if (SelfTestInput.TapIfIdle(host, key, 1))
                    {
                        lastTapUpdate = s.Update;
                        nextActionTime = now + 0.35;
                    }
                }
                else
                {
                    int steal = RowIndex(m, data, "Steal");
                    if (steal < 0) steal = RowIndex(m, data, "Mug");
                    if (steal < 0)
                    {
                        Finish(false, $"Rikku has neither Steal nor Mug in Special (ids={BitConverter.ToString(m.BattleIds)})");
                        yield break;
                    }
                    int cols = data.View.List.Columns > 0 ? data.View.List.Columns : 2;
                    int key = m.BattleCursor == steal
                        ? Confirm
                        : CommandList.Step(m.BattleCursor, steal, cols, m.BattleIds.Length / 2);
                    if (SelfTestInput.TapIfIdle(host, key, 1))
                    {
                        lastTapUpdate = s.Update;
                        nextActionTime = now + 0.35;
                    }
                }
                yield return null;
            }

            if (Late() || mimic == null)
            {
                Finish(false, $"timed out waiting for Mimic reveal (stoleTriggered={stoleTriggered}, mimic={mimic?.Model ?? "none"})");
                yield break;
            }

            // 4. Freeze so before/after and Remastered/Classic match frame-for-frame.
            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            world.DisableMeshMatrices = false;
            yield return WaitFrames(5);

            ushort slot = mimic.Slot;
            string model = mimic.Model;
            bool isOffWorld = world.MeshMatrices.IsOffWorld(slot);
            int entryCount = world.MeshMatrices.EntryCount;
            bool hasAfterBounds = world.MeshMatrices.TryGetSlotBounds(slot, out var afterBounds, out int afterCount);

            // Compute base-part bounds when MeshMatrices is disabled ("before" state).
            world.DisableMeshMatrices = true;
            yield return WaitFrames(5);
            var baseRenderers = new List<Renderer>();
            world.Renderers(slot, baseRenderers);
            Bounds beforeBounds = default;
            int beforeCount = 0;
            for (int i = 0; i < baseRenderers.Count; i++)
            {
                if (beforeCount == 0) beforeBounds = baseRenderers[i].bounds;
                else beforeBounds.Encapsulate(baseRenderers[i].bounds);
                beforeCount++;
            }

            // Restore fix and capture all 8 stills.
            world.DisableMeshMatrices = false;
            yield return WaitFrames(5);

            Debug.Log(FormattableString.Invariant(
                $"ffx mimic-look stats: tag={_tag} model={model} slot={slot} offWorld={isOffWorld} entries={entryCount} afterCount={afterCount} afterCenter=({afterBounds.center.x:F2},{afterBounds.center.y:F2},{afterBounds.center.z:F2}) afterSize=({afterBounds.size.x:F2},{afterBounds.size.y:F2},{afterBounds.size.z:F2}) beforeCount={beforeCount} beforeCenter=({beforeBounds.center.x:F2},{beforeBounds.center.y:F2},{beforeBounds.center.z:F2}) beforeSize=({beforeBounds.size.x:F2},{beforeBounds.size.y:F2},{beforeBounds.size.z:F2})"));

            string outDir = ResolvePath(_outDir);
            Directory.CreateDirectory(outDir);

            // Battle camera: after then before.
            world.CloseUp = null;
            world.DisableMeshMatrices = false;
            yield return SnapBothLooks(Path.Combine(outDir, $"{_tag}_battle_after"));

            world.DisableMeshMatrices = true;
            yield return SnapBothLooks(Path.Combine(outDir, $"{_tag}_battle_before"));

            // Close-up camera framed on the Mimic's full bounds from the battle camera's viewing direction (front-3/4).
            var cam = StateView3D.ClassicCamera;
            Vector3 target = hasAfterBounds ? afterBounds.center : (world.ActorRoot(slot)?.position ?? Vector3.zero);
            Vector3 toCam = cam != null ? (cam.transform.position - target) : new Vector3(0f, 0.3f, 1f);
            toCam.y = 0f;
            if (toCam.sqrMagnitude < 1e-4f) toCam = Vector3.forward;
            toCam.Normalize();
            // Rotate slightly for a clean front-3/4 view and elevate gently.
            Vector3 viewDir = (Quaternion.AngleAxis(18f, Vector3.up) * toCam + Vector3.up * 0.22f).normalized;
            float radius = hasAfterBounds ? Mathf.Max(afterBounds.extents.magnitude, 6f) : 12f;
            Vector3 eye = target + viewDir * (radius * 2.55f);

            world.CloseUpFov = 36f;
            world.CloseUp = (eye, target);

            world.DisableMeshMatrices = false;
            yield return SnapBothLooks(Path.Combine(outDir, $"{_tag}_closeup_after"));

            world.DisableMeshMatrices = true;
            yield return SnapBothLooks(Path.Combine(outDir, $"{_tag}_closeup_before"));

            world.CloseUp = null;
            world.DisableMeshMatrices = false;
            LiveLook.Set(false, "mimic-look");
            GameStateView.Frozen = false;
            host.HoldPause(this, false);

            bool ok = isOffWorld && hasAfterBounds && afterCount >= 20 && afterBounds.size.y > 5f;
            Finish(ok, FormattableString.Invariant(
                $"model={model} offWorld={isOffWorld} afterCount={afterCount} afterH={afterBounds.size.y:F2} beforeCount={beforeCount} beforeH={beforeBounds.size.y:F2}"));
        }

        private IEnumerator SnapBothLooks(string prefix)
        {
            LiveLook.Set(false, "mimic-look");
            yield return WaitFrames(6);
            yield return CapturePng(prefix + "_rem.png");

            LiveLook.Set(true, "mimic-look");
            yield return WaitFrames(6);
            yield return CapturePng(prefix + "_cla.png");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest mimic-look: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
