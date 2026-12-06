#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Camera = UnityEngine.Camera;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B108 self-check (<c>--selftest-weapon-group=battle|field</c>): verifies that held weapons/props are drawn
    /// and outlined with their holder in CTB avatars, battle target/hover outlines, and field hover, without shifting
    /// or shrinking avatar framing. Captures before/after pictures (toggling <see cref="ActorGroup.Disabled"/>) in one
    /// or both looks (<c>--wg-both-looks</c>), and optionally measures A/B frame-work cost (<c>--wg-cost=S</c>) for
    /// both avatar redraw and target outline passes.
    /// </summary>
    internal sealed class WeaponGroupSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c;
        private const double StallSeconds = 6.0;

        private string _mode = "";
        private string _dir = "";
        private bool _bothLooks;
        private double _costSeconds;
        private bool _started;
        private bool _finish;
        private Mouse? _mouse;
        private readonly List<ushort> _heldSlots = new(8);
        private readonly List<Renderer> _singleRenderers = new(16);
        private readonly List<Renderer> _groupRenderers = new(16);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? mode = GameSettings.Arg("selftest-weapon-group");
            if (string.IsNullOrEmpty(mode)) return;
            var go = new GameObject("Weapon-group self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<WeaponGroupSelfTest>();
            t._mode = mode.ToLowerInvariant();
            string dir = GameSettings.Arg("wg-dir") ?? "weapon-group";
            t._dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            t._bothLooks = GameSettings.Flag("wg-both-looks");
            if (double.TryParse(GameSettings.Arg("wg-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out double costS) && costS > 0)
                t._costSeconds = costS;
            BattlePortraits.AllLarge = GameSettings.Flag("portrait-large");
        }

        private void OnDestroy() => ReleaseMouse();

        private void ReleaseMouse()
        {
            if (_mouse == null) return;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(-10, -10) });
            InputSystem.RemoveDevice(_mouse);
            _mouse = null;
        }

        private void MoveMouse(Vector2 pos)
        {
            if (_mouse == null) _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual weapon-group mouse");
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = pos });
            InputSystem.Update();
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            Directory.CreateDirectory(_dir);
            if (_mode == "field") StartCoroutine(RunField(host));
            else if (_mode == "boss") StartCoroutine(RunBoss(host));
            else if (_mode == "offscreen") StartCoroutine(RunOffscreen(host));
            else StartCoroutine(RunBattle(host));
        }

        private IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private IEnumerator CaptureScreen(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_dir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return WaitFrames(3);
            Debug.Log($"ffx weapon-group: saved {path}");
        }

        private IEnumerator SetLookAndSettle(bool classic)
        {
            if (LiveLook.Classic != classic)
            {
                LiveLook.Set(classic, "selftest-weapon-group");
                yield return WaitFrames(8);
            }
        }

        private IEnumerator RunBattle(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            uint lastUpdate = 0;
            double lastProgress = Time.realtimeSinceStartupAsDouble;

            bool CheckAlive()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); return false; }
                if (now > deadline) { Finish(false, "timed out in battle check"); return false; }
                if (host.View.Current is { } cur)
                {
                    if (cur.Update != lastUpdate) { lastUpdate = cur.Update; lastProgress = now; }
                    else if (now - lastProgress > StallSeconds) { Finish(false, $"game stalled at update {cur.Update}"); return false; }
                }
                return true;
            }

            // Wait for battle start (either --battle=here or trigger requested battle from field)
            bool battleRequested = false;
            string battleArg = GameSettings.Arg("battle") ?? "3,0,0";
            int settleFrames = 0;
            double inBattleSince = -1;
            double nextIntroTap = 0;
            while (CheckAlive())
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle && BattleHudView.Current is { } hud && Ui.Instance is { } ui && BattleData.Shared.View.InBattle)
                {
                    if (inBattleSince < 0) inBattleSince = Time.realtimeSinceStartupAsDouble;
                    if (ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                        && hud.Portraits.InUseCount > 0 && hud.Portraits.Pending == 0)
                    {
                        if (++settleFrames >= 30) break;
                    }
                    else
                    {
                        settleFrames = 0;
                        // Advance battle-start dialogue (e.g. Sinspawn Echuilles intro) once in battle > 3s.
                        double nowT = Time.realtimeSinceStartupAsDouble;
                        if (nowT - inBattleSince > 3.0 && nowT >= nextIntroTap)
                        {
                            host.TapUpdates(Confirm, 2);
                            nextIntroTap = nowT + 1.2;
                        }
                    }
                }
                else if (s != null && !s.World.Battle && !battleRequested && battleArg != "here"
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && !s.World.MapLoading && !s.World.SceneLoading && s.World.PlayerControl
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    if (++settleFrames >= 20)
                    {
                        string[] parts = battleArg.Split(',');
                        if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int fm))
                        { Finish(false, "invalid --battle=F,G,N"); yield break; }
                        if (GameSettings.Arg("party") is { Length: 16 } party)
                        {
                            var bytes = new byte[8];
                            for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                            if (!host.Game!.SetBattleParty(bytes)) { Finish(false, "--party not written"); yield break; }
                        }
                        if (!host.Game!.RequestBattle(f, g, fm)) { Finish(false, $"battle {battleArg} not requested"); yield break; }
                        battleRequested = true;
                        settleFrames = 0;
                        Debug.Log($"ffx weapon-group: requested battle {battleArg}");
                    }
                }
                yield return null;
            }
            if (_finish) yield break;

            var snap = host.View.Current!;
            var world = StateView3D.Instance!;
            var portraits = BattleHudView.Current!.Portraits;
            var menu = Ui.Instance!.Battle;
            var view = BattleData.Shared.View;

            // 1. Audit party members, weapons, renderer counts, and avatar framing before vs after
            var partyWithWeapons = new List<(int Battler, ushort Slot, ushort WeaponSlot, string Model, string WeaponModel)>();
            var afterFraming = new Dictionary<int, (Vector3 Centre, float Radius, int HeldDraws)>();

            ActorGroup.Disabled = false;
            yield return WaitFrames(4);
            snap = host.View.Current!;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Slot < 0 || !b.Shown || b.Dead) continue;
                int cell = portraits.CellOf(b.Index);
                _heldSlots.Clear();
                ActorGroup.CollectHeldSlots(snap.Actors, b.Slot, _heldSlots);
                _singleRenderers.Clear();
                world.Renderers((ushort)b.Slot, _singleRenderers);
                _groupRenderers.Clear();
                world.GroupRenderers((ushort)b.Slot, snap.Actors, _groupRenderers);
                int heldDraws = cell >= 0 ? portraits.HeldDrawCount(cell) : 0;
                Vector3 fc = default;
                float fr = 0f;
                bool hasFrame = cell >= 0 && portraits.FramingOf(cell, out fc, out fr);
                if (hasFrame) afterFraming[b.Index] = (fc, fr, heldDraws);

                string actorModel = "";
                string weaponModel = "";
                foreach (var a in snap.Actors)
                {
                    if (a.Slot == b.Slot) actorModel = a.Model;
                    if (_heldSlots.Count > 0 && a.Slot == _heldSlots[0]) weaponModel = a.Model;
                }
                Debug.Log(FormattableString.Invariant(
                    $"ffx weapon-group: battler {b.Index} slot {b.Slot} ({actorModel}) monster={b.Monster} held={_heldSlots.Count} ({weaponModel}) singleR={_singleRenderers.Count} groupR={_groupRenderers.Count} avatarHeldDraws={heldDraws} frameR={fr:F2}"));
                if (!b.Monster && _heldSlots.Count > 0 && _groupRenderers.Count > _singleRenderers.Count)
                    partyWithWeapons.Add((b.Index, (ushort)b.Slot, _heldSlots[0], actorModel, weaponModel));
            }

            if (partyWithWeapons.Count == 0)
            {
                Finish(false, "no active party member with a held weapon found in battle");
                yield break;
            }

            // Check before (Disabled=true) framing matches after (Disabled=false) framing
            ActorGroup.Disabled = true;
            yield return WaitFrames(4);
            bool anyHeldDrawsSeen = false;
            foreach (var p in partyWithWeapons)
            {
                int cell = portraits.CellOf(p.Battler);
                if (cell < 0) continue;
                int beforeHeld = portraits.HeldDrawCount(cell);
                if (beforeHeld != 0)
                {
                    Finish(false, $"battler {p.Battler} still had {beforeHeld} held draws with Disabled=true");
                    yield break;
                }
                if (afterFraming.TryGetValue(p.Battler, out var af))
                {
                    if (af.HeldDraws > 0) anyHeldDrawsSeen = true;
                    if (portraits.FramingOf(cell, out var bc, out float br))
                    {
                        float rDiff = Mathf.Abs(br - af.Radius);
                        Debug.Log(FormattableString.Invariant(
                            $"ffx weapon-group: framing check battler {p.Battler} ({p.Model}+{p.WeaponModel}): before r={br:F3} after r={af.Radius:F3} (diff {rDiff:F4}), heldDraws before=0 after={af.HeldDraws}"));
                        if (rDiff > 0.25f)
                        {
                            Finish(false, $"avatar framing radius shifted for battler {p.Battler}: before {br:F3} vs after {af.Radius:F3}");
                            yield break;
                        }
                    }
                }
            }
            if (!anyHeldDrawsSeen)
            {
                Finish(false, "no party avatar drew any held weapon");
                yield break;
            }

            // Choose preferred character for target & hover outline (prefer Auron=2, Kimahri=3, Lulu=5, Yuna=1, Tidus=0)
            var chosen = partyWithWeapons[0];
            int[] priority = { 2, 3, 5, 1, 0, 4, 6 };
            foreach (int want in priority)
            {
                for (int i = 0; i < partyWithWeapons.Count; i++)
                    if (partyWithWeapons[i].Battler == want) { chosen = partyWithWeapons[i]; goto ChosenFound; }
            }
            ChosenFound:
            Debug.Log($"ffx weapon-group: chosen showcase party member battler {chosen.Battler} ({chosen.Model} + {chosen.WeaponModel})");

            // 2. Capture CTB avatar pictures (before & after) in requested look(s)
            bool startClassic = LiveLook.Classic;
            var looks = _bothLooks ? new[] { false, true } : new[] { startClassic };
            foreach (bool classic in looks)
            {
                yield return SetLookAndSettle(classic);
                string tag = classic ? "classic" : "remastered";

                ActorGroup.Disabled = true;
                yield return WaitFrames(4);
                portraits.Save(Path.Combine(_dir, $"portraits-before-{tag}.png"));
                yield return CaptureScreen($"ctb-before-{tag}");

                ActorGroup.Disabled = false;
                yield return WaitFrames(4);
                portraits.Save(Path.Combine(_dir, $"portraits-after-{tag}.png"));
                yield return CaptureScreen($"ctb-after-{tag}");
            }

            // 3. Optional portrait cost benchmark (target picker closed, A/B Disabled=true vs false)
            if (_costSeconds > 0)
            {
                yield return SetLookAndSettle(startClassic);
                yield return MeasureAvatarCost(portraits, _costSeconds);
            }

            // 4. Open target picker (Attack) and aim at chosen party member to verify target outline & weapon hover
            ActorGroup.Disabled = false;
            host.TapUpdates(Confirm, 2);
            double openWait = Time.realtimeSinceStartupAsDouble + 5.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < openWait)
            {
                if (host.View.Current?.Menus.BattleTarget is { Open: true }) break;
                yield return null;
            }
            if (_finish) yield break;
            if (host.View.Current?.Menus.BattleTarget is not { Open: true })
            {
                Finish(false, "target picker did not open after Confirm on Attack");
                yield break;
            }
            // Wait 1.0s (as AimAxesCheck does) so FFX finishes opening the target picker and accepts D-pad side swap.
            double settleTarget = Time.realtimeSinceStartupAsDouble + 1.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < settleTarget) yield return null;
            if (_finish) yield break;

            // Aim at chosen party member (swaps side to party automatically via AimWalk)
            BattleData.Shared.PickTarget?.Invoke(chosen.Battler, false);
            double aimWait = Time.realtimeSinceStartupAsDouble + 6.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < aimWait)
            {
                var bt = host.View.Current?.Menus.BattleTarget;
                if (bt is { Open: true } && bt.Character == chosen.Battler) break;
                yield return null;
            }
            if (_finish) yield break;
            yield return WaitFrames(8);
            var btNow = host.View.Current?.Menus.BattleTarget;
            Debug.Log($"ffx weapon-group: target picker on character {btNow?.Character} side {btNow?.Side} mask 0x{btNow?.Mask:x} outlined={menu.Outline.Outlined}");

            // Capture target outline before & after in requested look(s)
            foreach (bool classic in looks)
            {
                yield return SetLookAndSettle(classic);
                string tag = classic ? "classic" : "remastered";

                ActorGroup.Disabled = true;
                yield return WaitFrames(4);
                yield return CaptureScreen($"target-before-{tag}");

                ActorGroup.Disabled = false;
                yield return WaitFrames(4);
                yield return CaptureScreen($"target-after-{tag}");
            }

            // 5. Hover weapon in battle: pick another party member (or chosen if alone) and hover a point on their weapon
            var hoverTarget = chosen;
            for (int i = 0; i < partyWithWeapons.Count; i++)
                if (partyWithWeapons[i].Battler != chosen.Battler) { hoverTarget = partyWithWeapons[i]; break; }

            var cam = Ui.Camera ?? StateView3D.ClassicCamera;
            if (cam != null && TryFindWeaponPointOutsideBody(world, cam, hoverTarget.Slot, hoverTarget.WeaponSlot, out Vector2 weaponScreen, out bool outsideBody))
            {
                Debug.Log(FormattableString.Invariant(
                    $"ffx weapon-group: hovering battler {hoverTarget.Battler}'s weapon ({hoverTarget.WeaponModel}) at screen ({weaponScreen.x:F0},{weaponScreen.y:F0}) outsideBody={outsideBody}"));
                foreach (bool classic in looks)
                {
                    yield return SetLookAndSettle(classic);
                    string tag = classic ? "classic" : "remastered";

                    // Reset target cursor to chosen so hoverTarget starts un-aimed for each look.
                    MoveMouse(new Vector2(4f, 4f));
                    BattleData.Shared.PickTarget?.Invoke(chosen.Battler, false);
                    double resetWait = Time.realtimeSinceStartupAsDouble + 3.0;
                    while (CheckAlive() && Time.realtimeSinceStartupAsDouble < resetWait)
                    {
                        var bt = host.View.Current?.Menus.BattleTarget;
                        if (bt is { Open: true } && bt.Character == chosen.Battler) break;
                        yield return null;
                    }
                    yield return WaitFrames(4);

                    ActorGroup.Disabled = true;
                    MoveMouse(weaponScreen + new Vector2(1f, 0f));
                    yield return WaitFrames(2);
                    MoveMouse(weaponScreen);
                    yield return WaitFrames(4);
                    int beforeHover = menu.BodyHovered;
                    yield return CaptureScreen($"hover-before-{tag}");

                    ActorGroup.Disabled = false;
                    MoveMouse(weaponScreen + new Vector2(1f, 0f));
                    yield return WaitFrames(2);
                    MoveMouse(weaponScreen);
                    yield return WaitFrames(4);
                    int afterHover = menu.BodyHovered;
                    yield return CaptureScreen($"hover-after-{tag}");
                    Debug.Log($"ffx weapon-group: battle weapon hover ({tag}) battler={hoverTarget.Battler}: before BodyHovered={beforeHover}, after BodyHovered={afterHover}");
                }
                MoveMouse(new Vector2(4f, 4f));
                yield return WaitFrames(2);
            }
            else
            {
                Debug.LogWarning($"ffx weapon-group: could not project weapon screen point for battler {hoverTarget.Battler}");
            }

            // 6. Optional target outline cost benchmark (A/B Disabled=true vs false, portraits skipped to isolate outline pass)
            if (_costSeconds > 0)
            {
                yield return SetLookAndSettle(startClassic);
                yield return MeasureOutlineCost(menu.Outline, _costSeconds);
            }

            ActorGroup.Disabled = false;
            Finish(true, $"battle check passed ({partyWithWeapons.Count} party member(s) with weapons, chosen {chosen.Model}+{chosen.WeaponModel})");
        }

        private IEnumerator RunField(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            uint lastUpdate = 0;
            double lastProgress = Time.realtimeSinceStartupAsDouble;

            bool CheckAlive()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); return false; }
                if (now > deadline) { Finish(false, "timed out in field check"); return false; }
                if (host.View.Current is { } cur)
                {
                    if (cur.Update != lastUpdate) { lastUpdate = cur.Update; lastProgress = now; }
                    else if (now - lastProgress > StallSeconds) { Finish(false, $"game stalled at update {cur.Update}"); return false; }
                }
                return true;
            }

            while (CheckAlive())
            {
                var s = host.View.Current;
                if (s != null && !s.World.Battle && s.World.PlayerControl && !s.World.MapLoading && !s.World.SceneLoading
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                    break;
                yield return null;
            }
            if (_finish) yield break;

            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }
            MoveMouse(new Vector2(8f, 8f));
            double settle = Time.realtimeSinceStartupAsDouble + 3.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (_finish) yield break;
            ctrl.WarmUpNow();
            yield return WaitFrames(5);
            ctrl.WarmUpNow();

            var snap = host.View.Current!;
            var world = StateView3D.Instance!;
            var cam = StateView3D.ClassicCamera!;

            // Find first talkable actor on screen that holds a prop/weapon
            int holderSlot = -1;
            ushort propSlot = 0;
            Vector2 hoverPt = default;
            bool outsideBody = false;

            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.WorkerType != 1 || t.ActorSlot < 0) continue;
                if (ActorGroup.IsHeld(snap.Actors, t.ActorSlot)) continue;
                _heldSlots.Clear();
                ActorGroup.CollectHeldSlots(snap.Actors, t.ActorSlot, _heldSlots);
                if (_heldSlots.Count == 0) continue;
                for (int h = 0; h < _heldSlots.Count; h++)
                {
                    if (TryFindWeaponPointOutsideBody(world, cam, (ushort)t.ActorSlot, _heldSlots[h], out Vector2 pt, out bool outB))
                    {
                        holderSlot = t.ActorSlot;
                        propSlot = _heldSlots[h];
                        hoverPt = pt;
                        outsideBody = outB;
                        break;
                    }
                }
                if (holderSlot >= 0) break;
            }

            if (holderSlot < 0)
            {
                Finish(false, $"no talkable actor with a held prop visible on screen in {snap.World.Level}");
                yield break;
            }

            _singleRenderers.Clear();
            world.Renderers((ushort)holderSlot, _singleRenderers);
            _groupRenderers.Clear();
            world.GroupRenderers((ushort)holderSlot, snap.Actors, _groupRenderers);
            Debug.Log(FormattableString.Invariant(
                $"ffx weapon-group: field holder slot {holderSlot} prop slot {propSlot} at screen ({hoverPt.x:F0},{hoverPt.y:F0}) outsideBody={outsideBody}, singleR={_singleRenderers.Count} groupR={_groupRenderers.Count}"));

            bool startClassic = LiveLook.Classic;
            var looks = _bothLooks ? new[] { false, true } : new[] { startClassic };
            foreach (bool classic in looks)
            {
                yield return SetLookAndSettle(classic);
                string tag = classic ? "classic" : "remastered";

                ActorGroup.Disabled = true;
                MoveMouse(hoverPt + new Vector2(1f, 0f));
                yield return WaitFrames(2);
                MoveMouse(hoverPt);
                yield return WaitFrames(4);
                int beforeSlot = ctrl.OutlinedSlot;
                yield return CaptureScreen($"field-hover-before-{tag}");

                ActorGroup.Disabled = false;
                MoveMouse(hoverPt + new Vector2(1f, 0f));
                yield return WaitFrames(2);
                MoveMouse(hoverPt);
                yield return WaitFrames(4);
                int afterSlot = ctrl.OutlinedSlot;
                yield return CaptureScreen($"field-hover-after-{tag}");
                Debug.Log($"ffx weapon-group: field hover ({tag}): before OutlinedSlot={beforeSlot}, after OutlinedSlot={afterSlot} (expected {holderSlot})");
                if (afterSlot != holderSlot)
                {
                    Finish(false, $"field hover ({tag}) outlined slot {afterSlot}, expected holder {holderSlot}");
                    yield break;
                }
            }

            ActorGroup.Disabled = false;
            Finish(true, $"field hover check passed on {snap.World.Level} (holder {holderSlot} + prop {propSlot})");
        }

        private bool TryFindWeaponPointOutsideBody(StateView3D world, Camera cam, ushort bodySlot, ushort weaponSlot, out Vector2 screenPt, out bool outsideBody)
        {
            screenPt = default;
            outsideBody = false;
            if (!TryScreenRect(world, cam, weaponSlot, out Rect weaponRect, out Vector2 weaponCenter)) return false;
            bool hasBody = TryScreenRect(world, cam, bodySlot, out Rect bodyRect, out _);
            if (!hasBody || !bodyRect.Contains(weaponCenter))
            {
                screenPt = weaponCenter;
                outsideBody = !hasBody || !bodyRect.Contains(weaponCenter);
                return Inside(screenPt);
            }
            // Sample a small 5x5 grid inside the weapon's screen rect looking for a point outside the body rect.
            for (int iy = 0; iy < 5; iy++)
            {
                for (int ix = 0; ix < 5; ix++)
                {
                    float x = Mathf.Lerp(weaponRect.xMin + 2f, weaponRect.xMax - 2f, ix / 4f);
                    float y = Mathf.Lerp(weaponRect.yMin + 2f, weaponRect.yMax - 2f, iy / 4f);
                    var p = new Vector2(x, y);
                    if (Inside(p) && !bodyRect.Contains(p))
                    {
                        screenPt = p;
                        outsideBody = true;
                        return true;
                    }
                }
            }
            screenPt = weaponCenter;
            outsideBody = false;
            return Inside(screenPt);
        }

        private static bool Inside(Vector2 p) => p.x >= 4f && p.y >= 4f && p.x < Screen.width - 4f && p.y < Screen.height - 4f;

        private bool TryScreenRect(StateView3D world, Camera cam, ushort slot, out Rect rect, out Vector2 center)
        {
            rect = default;
            center = default;
            _singleRenderers.Clear();
            if (!world.Renderers(slot, _singleRenderers)) return false;
            Bounds b = _singleRenderers[0].bounds;
            for (int i = 1; i < _singleRenderers.Count; i++) b.Encapsulate(_singleRenderers[i].bounds);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            Vector3 c = b.center, e = b.extents;
            for (int k = 0; k < 8; k++)
            {
                var corner = c + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
                var sp = cam.WorldToScreenPoint(corner);
                if (sp.z <= 0f) return false;
                x0 = Mathf.Min(x0, sp.x); x1 = Mathf.Max(x1, sp.x);
                y0 = Mathf.Min(y0, sp.y); y1 = Mathf.Max(y1, sp.y);
            }
            rect = Rect.MinMaxRect(x0, y0, x1, y1);
            var cp = cam.WorldToScreenPoint(c);
            center = cp.z > 0f ? new Vector2(cp.x, cp.y) : rect.center;
            return rect.width >= 1f && rect.height >= 1f;
        }

        private static ProfilerRecorder TryRecorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static string FormatStats(List<double> values, out double mean, out double p95, out double p99)
        {
            if (values.Count == 0) { mean = p95 = p99 = 0; return "n/a"; }
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            mean = sum / values.Count;
            var sorted = new List<double>(values);
            sorted.Sort();
            p95 = sorted[Mathf.Clamp((int)Math.Ceiling(sorted.Count * 0.95) - 1, 0, sorted.Count - 1)];
            p99 = sorted[Mathf.Clamp((int)Math.Ceiling(sorted.Count * 0.99) - 1, 0, sorted.Count - 1)];
            return FormattableString.Invariant($"mean {mean:F3}ms / p95 {p95:F3}ms / p99 {p99:F3}ms (n={sorted.Count})");
        }

        private IEnumerator MeasureAvatarCost(BattlePortraits portraits, double secondsPerSegment)
        {
            yield return MeasureAB("avatar-redraw", secondsPerSegment,
                setup: isAfter => { ActorGroup.Disabled = !isAfter; BattlePortraits.SkipRender = false; },
                beginMeasure: () => { BattlePortraits.Ticks = BattlePortraits.ExecuteTicks = BattlePortraits.Bytes = 0; BattlePortraits.Measure = true; },
                endMeasure: () => { BattlePortraits.Measure = false; return ((double)BattlePortraits.Ticks / Stopwatch.Frequency * 1000.0, BattlePortraits.Bytes); });
        }

        private IEnumerator MeasureOutlineCost(BattleTargetOutline outline, double secondsPerSegment)
        {
            bool prevSkip = BattlePortraits.SkipRender;
            try
            {
                yield return MeasureAB("target-outline", secondsPerSegment,
                    setup: isAfter => { ActorGroup.Disabled = !isAfter; BattlePortraits.SkipRender = true; },
                    beginMeasure: () => { BattleTargetOutline.Ticks = 0; BattleTargetOutline.Measure = true; },
                    endMeasure: () => { BattleTargetOutline.Measure = false; return ((double)BattleTargetOutline.Ticks / Stopwatch.Frequency * 1000.0, 0L); });
            }
            finally
            {
                BattlePortraits.SkipRender = prevSkip;
            }
        }

        private IEnumerator MeasureAB(
            string label,
            double secondsPerSegment,
            Action<bool> setup,
            Action beginMeasure,
            Func<(double OwnMs, long Bytes)> endMeasure)
        {
            int prevSync = QualitySettings.vSyncCount, prevRate = Application.targetFrameRate;
            bool prevDisabled = ActorGroup.Disabled;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var mainRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var waitRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWaitRec = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var targetFpsRec = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var renderRec = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpuRec = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];

            var phases = new (string Name, bool After)[]
            {
                ("before-1", false),
                ("after-1", true),
                ("before-2", false),
                ("after-2", true),
            };
            var befM = new List<double>(4096); var befR = new List<double>(4096); var befG = new List<double>(4096);
            var aftM = new List<double>(4096); var aftR = new List<double>(4096); var aftG = new List<double>(4096);
            double befOwn = 0, aftOwn = 0;
            long befBytes = 0, aftBytes = 0;
            int befFrames = 0, aftFrames = 0;

            try
            {
                foreach (var p in phases)
                {
                    setup(p.After);
                    double warmEnd = Time.realtimeSinceStartupAsDouble + 1.0;
                    while (Time.realtimeSinceStartupAsDouble < warmEnd && !_finish) yield return null;
                    if (_finish) yield break;

                    beginMeasure();
                    var mList = new List<double>(2048);
                    var rList = new List<double>(2048);
                    var gList = new List<double>(2048);
                    int frames = 0;

                    double end = Time.realtimeSinceStartupAsDouble + secondsPerSegment;
                    while (Time.realtimeSinceStartupAsDouble < end && !_finish)
                    {
                        yield return null;
                        if (_finish) yield break;
                        frames++;
                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double wFps = targetFpsRec.Valid && targetFpsRec.Count > 0 && targetFpsRec.LastValue >= 0 ? targetFpsRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx) + wFps;
                        if (m > 0) mList.Add(Math.Max(0.0, m - w));
                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            rList.Add(renderRec.LastValue * 1e-6);
                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                                g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gList.Add(g);
                    }

                    var (ownMs, bytes) = endMeasure();
                    if (p.After)
                    {
                        aftM.AddRange(mList); aftR.AddRange(rList); aftG.AddRange(gList);
                        aftOwn += ownMs; aftBytes += bytes; aftFrames += Math.Max(1, frames);
                    }
                    else
                    {
                        befM.AddRange(mList); befR.AddRange(rList); befG.AddRange(gList);
                        befOwn += ownMs; befBytes += bytes; befFrames += Math.Max(1, frames);
                    }
                    Debug.Log(FormattableString.Invariant(
                        $"ffx weapon-group cost {label} {p.Name} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}): mainWork {FormatStats(mList, out _, out _, out _)} | render {FormatStats(rList, out _, out _, out _)} | gpu {FormatStats(gList, out _, out _, out _)} | own {ownMs / Math.Max(1, frames):F4}ms ({(double)bytes / Math.Max(1, frames):F1}B/f)"));
                }

                string sBefM = FormatStats(befM, out double bm, out double bp95, out double bp99);
                string sBefR = FormatStats(befR, out double brm, out double brp95, out double brp99);
                string sBefG = FormatStats(befG, out double bgm, out double bgp95, out double bgp99);
                string sAftM = FormatStats(aftM, out double am, out double ap95, out double ap99);
                string sAftR = FormatStats(aftR, out double arm, out double arp95, out double arp99);
                string sAftG = FormatStats(aftG, out double agm, out double agp95, out double agp99);
                Debug.Log(string.Join("\n",
                    FormattableString.Invariant($"ffx weapon-group COST SUMMARY {label} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType}):"),
                    FormattableString.Invariant($"  before: mainWork {sBefM} | render {sBefR} | gpu {sBefG} | own {befOwn / Math.Max(1, befFrames):F4}ms ({(double)befBytes / Math.Max(1, befFrames):F1}B/f)"),
                    FormattableString.Invariant($"  after : mainWork {sAftM} | render {sAftR} | gpu {sAftG} | own {aftOwn / Math.Max(1, aftFrames):F4}ms ({(double)aftBytes / Math.Max(1, aftFrames):F1}B/f)"),
                    FormattableString.Invariant($"  DELTA : mainWork {am - bm:+0.000;-0.000}ms (p95 {ap95 - bp95:+0.000;-0.000} p99 {ap99 - bp99:+0.000;-0.000}) | render {arm - brm:+0.000;-0.000}ms (p95 {arp95 - brp95:+0.000;-0.000} p99 {arp99 - brp99:+0.000;-0.000}) | gpu {agm - bgm:+0.000;-0.000}ms (p95 {agp95 - bgp95:+0.000;-0.000} p99 {agp99 - bgp99:+0.000;-0.000})")));
            }
            finally
            {
                mainRec.Dispose(); waitRec.Dispose(); gfxWaitRec.Dispose(); targetFpsRec.Dispose(); renderRec.Dispose(); gpuRec.Dispose();
                ActorGroup.Disabled = prevDisabled;
                QualitySettings.vSyncCount = prevSync;
                Application.targetFrameRate = prevRate;
            }
        }

        private IEnumerator RunBoss(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            uint lastUpdate = 0;
            double lastProgress = Time.realtimeSinceStartupAsDouble;

            bool CheckAlive()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); return false; }
                if (now > deadline) { Finish(false, "timed out in boss check"); return false; }
                if (host.View.Current is { } cur)
                {
                    if (cur.Update != lastUpdate) { lastUpdate = cur.Update; lastProgress = now; }
                    else if (now - lastProgress > StallSeconds) { Finish(false, $"game stalled at update {cur.Update}"); return false; }
                }
                return true;
            }

            bool battleRequested = false;
            string battleArg = GameSettings.Arg("battle") ?? "11,0,0";
            string prefix = GameSettings.Arg("wg-prefix") ?? ("boss-" + battleArg.Replace(',', '-'));
            bool openGeneaux = GameSettings.Flag("wg-geneaux-open");
            int settleFrames = 0;
            double inBattleSince = -1;
            double nextIntroTap = 0;
            while (CheckAlive())
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle && BattleHudView.Current is { } hud && Ui.Instance is { } ui && BattleData.Shared.View.InBattle)
                {
                    if (inBattleSince < 0) inBattleSince = Time.realtimeSinceStartupAsDouble;
                    if (ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                        && hud.Portraits.InUseCount > 0 && hud.Portraits.Pending == 0)
                    {
                        if (++settleFrames >= 30) break;
                    }
                    else
                    {
                        settleFrames = 0;
                        // Advance battle-start dialogue (e.g. Sinspawn Echuilles intro) once in battle > 3s.
                        double nowT = Time.realtimeSinceStartupAsDouble;
                        if (nowT - inBattleSince > 3.0 && nowT >= nextIntroTap)
                        {
                            host.TapUpdates(Confirm, 2);
                            nextIntroTap = nowT + 1.2;
                        }
                    }
                }
                else if (s != null && !s.World.Battle && !battleRequested && battleArg != "here"
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && !s.World.MapLoading && !s.World.SceneLoading && s.World.PlayerControl
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    if (++settleFrames >= 20)
                    {
                        string[] parts = battleArg.Split(',');
                        if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int fm))
                        { Finish(false, "invalid --battle=F,G,N"); yield break; }
                        if (GameSettings.Arg("party") is { Length: 16 } party)
                        {
                            var bytes = new byte[8];
                            for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                            host.Game!.SetBattleParty(bytes);
                        }
                        if (!host.Game!.RequestBattle(f, g, fm)) { Finish(false, $"battle {battleArg} not requested"); yield break; }
                        battleRequested = true;
                        settleFrames = 0;
                    }
                }
                yield return null;
            }
            if (_finish) yield break;

            var portraits = BattleHudView.Current!.Portraits;
            yield return CaptureBossPair(portraits, prefix + "-start");

            if (openGeneaux)
            {
                // Kill both tentacles (battler indices > 20), then wait for Geneaux's turn to open its shell and capture again.
                double fightDeadline = Time.realtimeSinceStartupAsDouble + 120.0;
                double nextAction = 0;
                bool tentaclesDead = false;
                bool sawGeneauxAct = false;
                while (CheckAlive() && Time.realtimeSinceStartupAsDouble < fightDeadline)
                {
                    var v = BattleData.Shared.View;
                    int aliveTentacles = 0;
                    int targetTentacle = -1;
                    for (int i = 0; i < v.BattlerCount; i++)
                    {
                        var b = v.Battlers[i];
                        if (!b.Monster || b.Index == 20 || !b.Shown || b.Dead) continue;
                        aliveTentacles++;
                        if (targetTentacle < 0) targetTentacle = b.Index;
                    }
                    if (aliveTentacles == 0)
                    {
                        tentaclesDead = true;
                        if (v.ActingActor == 20) sawGeneauxAct = true;
                        // Pass party turns (Defend = 0x16 / 'u' / Triangle or attack Geneaux once) until Geneaux acts and opens.
                        if (sawGeneauxAct && v.ActingActor == BattleView.NoActor && Ui.Instance is { } ui2 && ui2.Battle.Commands.Cursor >= 0 && portraits.Pending == 0)
                        {
                            yield return WaitFrames(45);
                            break;
                        }
                        if (!sawGeneauxAct && Time.realtimeSinceStartupAsDouble >= nextAction)
                        {
                            var curS = host.View.Current;
                            if (curS?.Menus.BattleTarget is { Open: true })
                            {
                                BattleData.Shared.PickTarget?.Invoke(20, true);
                                nextAction = Time.realtimeSinceStartupAsDouble + 1.0;
                            }
                            else if (Ui.Instance is { } ui3 && ui3.Battle.Commands.Cursor >= 0)
                            {
                                host.TapUpdates(Confirm, 2);
                                nextAction = Time.realtimeSinceStartupAsDouble + 0.6;
                            }
                        }
                    }
                    else if (!tentaclesDead && Time.realtimeSinceStartupAsDouble >= nextAction)
                    {
                        var curS = host.View.Current;
                        if (curS?.Menus.BattleTarget is { Open: true })
                        {
                            BattleData.Shared.PickTarget?.Invoke(targetTentacle, true);
                            nextAction = Time.realtimeSinceStartupAsDouble + 1.0;
                        }
                        else if (Ui.Instance is { } ui2 && ui2.Battle.Commands.Cursor >= 0)
                        {
                            host.TapUpdates(Confirm, 2);
                            nextAction = Time.realtimeSinceStartupAsDouble + 0.6;
                        }
                    }
                    yield return null;
                }
                if (_finish) yield break;
                yield return CaptureBossPair(portraits, prefix + "-open");
            }

            PortraitFraming.LegacyMidpoint = false;
            Finish(true, $"boss check passed ({prefix})");
        }

        private IEnumerator CaptureBossPair(BattlePortraits portraits, string tag)
        {
            PortraitFraming.LegacyMidpoint = true;
            double waitBefore = Time.realtimeSinceStartupAsDouble + 1.4;
            while (Time.realtimeSinceStartupAsDouble < waitBefore) yield return null;
            Debug.Log($"ffx weapon-group boss {tag} BEFORE: {portraits.Describe()}");
            portraits.Save(Path.Combine(_dir, tag + "-portraits-before.png"));
            yield return CaptureScreen(tag + "-before");

            PortraitFraming.LegacyMidpoint = false;
            double waitAfter = Time.realtimeSinceStartupAsDouble + 1.4;
            while (Time.realtimeSinceStartupAsDouble < waitAfter) yield return null;
            Debug.Log($"ffx weapon-group boss {tag} AFTER: {portraits.Describe()}");
            portraits.Save(Path.Combine(_dir, tag + "-portraits-after.png"));
            yield return CaptureScreen(tag + "-after");
        }

        private IEnumerator RunOffscreen(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            uint lastUpdate = 0;
            double lastProgress = Time.realtimeSinceStartupAsDouble;

            bool CheckAlive()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); return false; }
                if (now > deadline) { Finish(false, "timed out in offscreen check"); return false; }
                if (host.View.Current is { } cur)
                {
                    if (cur.Update != lastUpdate) { lastUpdate = cur.Update; lastProgress = now; }
                    else if (now - lastProgress > StallSeconds) { Finish(false, $"game stalled at update {cur.Update}"); return false; }
                }
                return true;
            }

            bool battleRequested = false;
            string battleArg = GameSettings.Arg("battle") ?? "3,0,0";
            int settleFrames = 0;
            double inBattleSince = -1;
            double nextIntroTap = 0;
            while (CheckAlive())
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle && BattleHudView.Current is { } hud && Ui.Instance is { } ui && BattleData.Shared.View.InBattle)
                {
                    if (inBattleSince < 0) inBattleSince = Time.realtimeSinceStartupAsDouble;
                    if (ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                        && hud.Portraits.InUseCount > 0 && hud.Portraits.Pending == 0)
                    {
                        if (++settleFrames >= 30) break;
                    }
                    else
                    {
                        settleFrames = 0;
                        // Advance battle-start dialogue (e.g. Sinspawn Echuilles intro) once in battle > 3s.
                        double nowT = Time.realtimeSinceStartupAsDouble;
                        if (nowT - inBattleSince > 3.0 && nowT >= nextIntroTap)
                        {
                            host.TapUpdates(Confirm, 2);
                            nextIntroTap = nowT + 1.2;
                        }
                    }
                }
                else if (s != null && !s.World.Battle && !battleRequested && battleArg != "here"
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && !s.World.MapLoading && !s.World.SceneLoading && s.World.PlayerControl
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    if (++settleFrames >= 20)
                    {
                        string[] parts = battleArg.Split(',');
                        if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int fm))
                        { Finish(false, "invalid --battle=F,G,N"); yield break; }
                        if (!host.Game!.RequestBattle(f, g, fm)) { Finish(false, $"battle {battleArg} not requested"); yield break; }
                        battleRequested = true;
                        settleFrames = 0;
                    }
                }
                yield return null;
            }
            if (_finish) yield break;

            var portraits = BattleHudView.Current!.Portraits;
            var view = BattleData.Shared.View;

            // Open target picker (defaults to enemy side, which frequently puts party members off-camera)
            host.TapUpdates(Confirm, 2);
            double openWait = Time.realtimeSinceStartupAsDouble + 4.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < openWait && host.View.Current?.Menus.BattleTarget is not { Open: true })
                yield return null;
            double settleOpen = Time.realtimeSinceStartupAsDouble + 1.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < settleOpen) yield return null;

            // Check a party member off-camera first (while camera looks at enemies)
            int offParty = FindOffscreenBattler(host.View.Current!, view, wantMonster: false, out bool partyCulled, out bool partySkinVisible);
            if (offParty >= 0 && portraits.CellOf(offParty) is var pCell and >= 0)
            {
                BattlePortraits.OffscreenFreeze = true;
                yield return WaitFrames(6);
                var pBefA = ReadCellPixels(portraits, pCell);
                double pw1 = Time.realtimeSinceStartupAsDouble + 0.6;
                while (Time.realtimeSinceStartupAsDouble < pw1) yield return null;
                var pBefB = ReadCellPixels(portraits, pCell);
                float pDiffBefore = MeanRgbDiff(pBefA, pBefB);

                BattlePortraits.OffscreenFreeze = false;
                yield return WaitFrames(6);
                var pAftA = ReadCellPixels(portraits, pCell);
                double pw2 = Time.realtimeSinceStartupAsDouble + 0.6;
                while (Time.realtimeSinceStartupAsDouble < pw2) yield return null;
                var pAftB = ReadCellPixels(portraits, pCell);
                float pDiffAfter = MeanRgbDiff(pAftA, pAftB);
                Debug.Log(FormattableString.Invariant(
                    $"ffx weapon-group offscreen PARTY motion battler {offParty} (culledByGame={partyCulled}, skinVisible={partySkinVisible}): before diff={pDiffBefore:F5}, after diff={pDiffAfter:F5}"));
            }

            // Now aim at a party member so the battle camera turns to the party (putting enemies off-camera).
            int firstParty = -1;
            for (int i = 0; i < view.BattlerCount; i++)
                if (!view.Battlers[i].Monster && view.Battlers[i].Shown && !view.Battlers[i].Dead) { firstParty = view.Battlers[i].Index; break; }
            if (firstParty >= 0)
            {
                BattleData.Shared.PickTarget?.Invoke(firstParty, false);
                double swapWait = Time.realtimeSinceStartupAsDouble + 4.0;
                while (CheckAlive() && Time.realtimeSinceStartupAsDouble < swapWait)
                {
                    if (host.View.Current?.Menus.BattleTarget is { Open: true, Side: 0 }) break;
                    yield return null;
                }
                yield return WaitFrames(15);
            }

            // Wait up to 8 s for any enemy to be off-camera (CulledByGameCamera or !skin.isVisible / outside frustum)
            int offEnemy = -1;
            bool enemyCulledByGame = false;
            bool enemySkinVisible = true;
            double scanEnd = Time.realtimeSinceStartupAsDouble + 8.0;
            while (CheckAlive() && Time.realtimeSinceStartupAsDouble < scanEnd)
            {
                offEnemy = FindOffscreenBattler(host.View.Current!, view, wantMonster: true, out enemyCulledByGame, out enemySkinVisible);
                if (offEnemy >= 0 && (enemyCulledByGame || !enemySkinVisible)) break;
                yield return WaitFrames(5);
            }
            if (_finish) yield break;

            // Log all battlers' cull & skin.isVisible states
            var snapNow = host.View.Current!;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Slot < 0 || !b.Shown || b.Dead) continue;
                foreach (var a in snapNow.Actors)
                {
                    if (a.Slot != b.Slot) continue;
                    bool vis = IsAnySkinVisible((ushort)a.Slot);
                    bool bCam = GameStateView.HiddenByBattleCamera(a, snapNow.Effects.Magic);
                    Debug.Log($"ffx weapon-group offscreen state: battler {b.Index} ({a.Model}) monster={b.Monster} drawn={a.Drawn} hidden=0x{a.Hidden:x} flags=0x{a.Flags:x} culled={GameStateView.CulledByGameCamera(a, snapNow.Effects.Magic)} battleCamHidden={bCam} skinVisible={vis}");
                    break;
                }
            }

            if (offEnemy < 0)
            {
                for (int i = 0; i < view.BattlerCount; i++)
                    if (view.Battlers[i].Monster && view.Battlers[i].Shown && !view.Battlers[i].Dead) { offEnemy = view.Battlers[i].Index; break; }
            }

            int cell = offEnemy >= 0 ? portraits.CellOf(offEnemy) : -1;
            if (cell < 0) { Finish(false, "no enemy avatar cell found"); yield break; }

            // Measure pixel motion with OffscreenFreeze=true (BEFORE) vs OffscreenFreeze=false (AFTER)
            BattlePortraits.OffscreenFreeze = true;
            yield return WaitFrames(6);
            var befA = ReadCellPixels(portraits, cell);
            yield return CaptureScreen("offscreen-before-t0");
            double wait1 = Time.realtimeSinceStartupAsDouble + 0.6;
            while (Time.realtimeSinceStartupAsDouble < wait1) yield return null;
            var befB = ReadCellPixels(portraits, cell);
            yield return CaptureScreen("offscreen-before-t1");
            float diffBefore = MeanRgbDiff(befA, befB);

            BattlePortraits.OffscreenFreeze = false;
            yield return WaitFrames(6);
            var aftA = ReadCellPixels(portraits, cell);
            portraits.Save(Path.Combine(_dir, "offscreen-portraits-t0.png"));
            yield return CaptureScreen("offscreen-after-t0");
            double wait2 = Time.realtimeSinceStartupAsDouble + 0.6;
            while (Time.realtimeSinceStartupAsDouble < wait2) yield return null;
            var aftB = ReadCellPixels(portraits, cell);
            portraits.Save(Path.Combine(_dir, "offscreen-portraits-t1.png"));
            yield return CaptureScreen("offscreen-after-t1");
            float diffAfter = MeanRgbDiff(aftA, aftB);

            Debug.Log(FormattableString.Invariant(
                $"ffx weapon-group offscreen motion battler {offEnemy} (culledByGame={enemyCulledByGame}, skinVisible={enemySkinVisible}, culledDrawnLast={portraits.CulledDrawnLast}): before diff={diffBefore:F5}, after diff={diffAfter:F5}"));

            // Also run one attack turn so we observe any MsSetChrVisibleCamera (hidden=0x12) frames in live battle.
            if (host.View.Current?.Menus.BattleTarget is { Open: true })
            {
                BattlePortraits.OffscreenFreeze = false;
                BattleData.Shared.PickTarget?.Invoke(offEnemy, true);
                double actEnd = Time.realtimeSinceStartupAsDouble + 6.0;
                int camHiddenFrames = 0, culledDrawnTotal = 0;
                while (CheckAlive() && Time.realtimeSinceStartupAsDouble < actEnd)
                {
                    var curS = host.View.Current;
                    if (curS != null)
                    {
                        bool anyHidden = false;
                        for (int i = 0; i < view.BattlerCount; i++)
                        {
                            var b = view.Battlers[i];
                            if (b.Slot < 0 || !b.Shown || b.Dead) continue;
                            foreach (var a in curS.Actors)
                                if (a.Slot == b.Slot && (GameStateView.HiddenByBattleCamera(a, curS.Effects.Magic) || GameStateView.CulledByGameCamera(a, curS.Effects.Magic)))
                                { anyHidden = true; break; }
                            if (anyHidden) break;
                        }
                        if (anyHidden) camHiddenFrames++;
                        culledDrawnTotal += portraits.CulledDrawnLast;
                    }
                    yield return null;
                }
                Debug.Log($"ffx weapon-group offscreen action probe: camHiddenFrames={camHiddenFrames}, culledDrawnTotal={culledDrawnTotal}");
            }

            if (_costSeconds > 0)
            {
                yield return MeasureAB("offscreen-pose", _costSeconds,
                    setup: isAfter => { BattlePortraits.OffscreenFreeze = !isAfter; },
                    beginMeasure: () => { BattlePortraits.Ticks = BattlePortraits.ExecuteTicks = BattlePortraits.Bytes = 0; BattlePortraits.Measure = true; },
                    endMeasure: () => { BattlePortraits.Measure = false; return ((double)BattlePortraits.Ticks / Stopwatch.Frequency * 1000.0, BattlePortraits.Bytes); });
            }

            BattlePortraits.OffscreenFreeze = false;
            if ((enemyCulledByGame || !enemySkinVisible) && diffAfter <= 0.0002f)
            {
                Finish(false, $"off-camera enemy battler {offEnemy} did not animate (diffAfter={diffAfter:F5})");
                yield break;
            }
            Finish(true, $"offscreen check passed (battler {offEnemy}, culled={enemyCulledByGame}, skinVisible={enemySkinVisible}, before={diffBefore:F5}, after={diffAfter:F5})");
        }

        private static bool IsAnySkinVisible(ushort slot)
        {
            if (StateView3D.Instance?.ActorModel(slot) is not { } model) return false;
            for (int i = 0; i < model.Parts.Count; i++)
                if (model.Parts[i].Renderer is SkinnedMeshRenderer skin && skin.isVisible) return true;
            return false;
        }

        private static int FindOffscreenBattler(Snapshot cur, BattleView view, bool wantMonster, out bool culledByGame, out bool skinVisible)
        {
            culledByGame = false;
            skinVisible = true;
            var cam = StateView3D.ClassicCamera;
            var planes = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;
            int fallback = -1;
            bool fallbackSkinVis = true;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Monster != wantMonster || b.Slot < 0 || !b.Shown || b.Dead) continue;
                foreach (var a in cur.Actors)
                {
                    if (a.Slot != b.Slot) continue;
                    bool culled = GameStateView.CulledByGameCamera(a, cur.Effects.Magic) || GameStateView.HiddenByBattleCamera(a, cur.Effects.Magic);
                    bool sVis = IsAnySkinVisible(a.Slot);
                    bool offFrustum = planes != null && !GeometryUtility.TestPlanesAABB(planes, new Bounds(GameStateView.FieldPoint(a.Position) + Vector3.up * 5f, Vector3.one * 8f));
                    if (culled) { culledByGame = true; skinVisible = sVis; return b.Index; }
                    if (!sVis) { skinVisible = false; return b.Index; }
                    if (offFrustum && fallback < 0) { fallback = b.Index; fallbackSkinVis = sVis; }
                    break;
                }
            }
            skinVisible = fallbackSkinVis;
            return fallback;
        }

        private static Color[] ReadCellPixels(BattlePortraits portraits, int cell)
        {
            if (portraits.Texture == null) return Array.Empty<Color>();
            int size = portraits.Size(cell);
            var uv = portraits.Uv(cell);
            int x0 = Mathf.RoundToInt(uv.x * portraits.Width);
            int y0 = Mathf.RoundToInt(uv.y * portraits.Height);
            var prev = RenderTexture.active;
            RenderTexture.active = portraits.Texture;
            var tex = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            tex.ReadPixels(new Rect(x0, y0, size, size), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetPixels();
            UnityEngine.Object.Destroy(tex);
            return px;
        }

        private static float MeanRgbDiff(Color[] a, Color[] b)
        {
            int n = Mathf.Min(a.Length, b.Length);
            if (n == 0) return 0f;
            double sum = 0;
            for (int i = 0; i < n; i++)
                sum += Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
            return (float)(sum / (3.0 * n));
        }

        private void Finish(bool ok, string message)
        {
            if (_finish) return;
            _finish = true;
            ActorGroup.Disabled = false;
            BattlePortraits.OffscreenFreeze = false;
            PortraitFraming.LegacyMidpoint = false;
            ReleaseMouse();
            Debug.Log(ok ? $"ffx weapon-group PASS: {message}" : $"ffx weapon-group FAIL: {message}");
            if (!ok) Debug.LogError($"ffx weapon-group FAIL: {message}");
#if !UNITY_EDITOR
            Application.Quit(ok ? 0 : 1);
#endif
        }
    }
}
