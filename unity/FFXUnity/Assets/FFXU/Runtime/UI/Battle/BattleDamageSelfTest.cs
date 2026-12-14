#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Media;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B84's damage-number check:
    /// <list type="bullet">
    /// <item><c>--selftest-damage-numbers --loadpack=SAVE [--damage-shots=DIR] [--damage-probe-only]</c>: advances
    /// through the S.S. Liki cutscene/movies into Sin's Fin, casts Lulu's Thunder and Wakka's Attack on Sin's Fin
    /// (<c>m113</c>), logs every <see cref="BattleNumber"/> with its actor, world/viewport position, renderer bounds
    /// and placed label box, and captures a picture of each hit.</item>
    /// <item><c>--selftest-damage-numbers --devsave=7 --battle=F,G,N [--damage-shots=DIR]</c>: requests a normal
    /// battle, confirms Attack on the first foe, logs the damage number placement, and captures a picture.</item>
    /// </list>
    /// Lane B330: at every speed it also times each number's real on-screen life (the frames it is drawn, first to
    /// last): one <c>ffx dmg: LIFE</c> line a number (<c>span</c> its real on-screen time, <c>clock</c> the number's
    /// own clock over it: at ×1 the game's ticks, above ×1 FFXU's real clock, which holds while the game gives no
    /// update for longer than its usual frame; <c>held</c> the rest of the span: the frames at its two ends, and a
    /// paused or stalling game; <c>maxGap</c> the longest time between two of the game's updates over it) and the
    /// PASS/FAIL line's <c>lives=..</c> summary. The first number must stay <c>--damage-linger-min-ms</c> (850) on screen, so a run above ×1
    /// fails where numbers fade at the game's pace; the check waits for the first number to leave the screen before
    /// it ends (not with <c>--damage-probe-only</c>). A number's place (its "visible" count) is judged at the first
    /// frame its label is laid out: one first shown in the logged frame has no layout yet (lane B330). One
    /// <c>ffx dmg: ALLOC</c> line, before the first LIFE line, says what the numbers' code allocated over that
    /// number's life after its first frame (the player's allocation counter, frame by frame: the frames that made,
    /// wrote or hid a label, the others, and which of those held a byte).
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class BattleDamageSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, SwitchParty = 0x1e, Defend = 0x2f;
        private const int Wakka = 4, Lulu = 5;

        private string _dir = "", _look = "remastered";
        private bool _sinFinMode, _probeOnly, _finish;
        private bool _battleRequested, _dumpedBattle, _wakkaDone, _luluDone, _normalDone;
        private bool _wakkaShot, _luluShot, _normalShot;
        private int _finIndex = -1;
        private string _action = "";
        private double _started, _nextTap, _nextSkip, _battleEnteredAt = -1, _aimRequestedAt = -1, _lastUpdateAt = -1;
        private uint _lastLoggedUpdate = uint.MaxValue, _lastSeenUpdate = uint.MaxValue;
        private int _aimRequestedFor = -1;
        private int _finNumbersSeen, _finNumbersVisible, _normalNumbersSeen, _normalNumbersVisible;
        private readonly List<Renderer> _renderers = new List<Renderer>();
        private bool _capturing;

        /// <summary>Lane B330: one number as it stayed on screen: from its first drawn frame to its last.</summary>
        private sealed class Life
        {
            internal int Battler, Number, Frames, Misses, GameAgeFirst = -1, GameAgeLast = -1, Updates = 1;
            internal uint UpdateFirst, UpdateLast;
            internal string Text = "";
            internal double First, Last;
            /// <summary>
            /// When the game's update last changed while the number was drawn (the real clock), and the longest time
            /// between two of its updates over the life, in ms (lane B330 review).
            /// </summary>
            internal double UpdateAt;
            internal int MaxGapMs;
            /// <summary>The age drawn (<see cref="BattleHudView.PopAge"/>), in game ticks: the number's own clock.</summary>
            internal float AgeFirst, AgeLast;
            internal bool Closed;
        }
        private readonly List<Life> _lives = new List<Life>();
        private Life? _firstLife;
        private int _lingerMinMs, _lifeCount, _shortLives;
        private double _shotDoneAt = -1;
        /// <summary>
        /// Lane B330: a counted number whose label had no layout yet in the frame it was logged (its box is NaN): its
        /// place is checked at the first frame the label is laid out.
        /// </summary>
        private bool _placePending, _placePendingSinFin;
        private int _placeBattler;
        private string _placeText = "";
        /// <summary>
        /// Lane B330: the numbers' code counts what it allocates (<see cref="BattleHudView.CountAllocations"/>); what
        /// matters is what came after the first number's second frame (its label built, the picture of the hit taken
        /// at the end of its first), logged (<c>ffx dmg: ALLOC</c>) as that number's life ends.
        /// </summary>
        private bool _allocOn;
        private BattleHudView.AllocTally _allocStart;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-damage-numbers")) return;
            new GameObject("Battle damage number check").AddComponent<BattleDamageSelfTest>();
        }

        private void Awake()
        {
            string dir = GameSettings.Arg("damage-shots") ?? "damage-shots";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _sinFinMode = GameSettings.Arg("loadpack") != null || GameSettings.Arg("damage-mode") == "sinfin";
            _probeOnly = GameSettings.Flag("damage-probe-only");
            _look = Looks.LiveLook.Classic ? "classic" : "remastered";
            _lingerMinMs = GameSettings.Int("damage-linger-min-ms", 850);
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 210))
            {
                var st = host.View.Current;
                Finish(false, $"timed out (sinFin={_sinFinMode} battle={st?.World.Battle} map={st?.World.Level} action={_action} wakka={_wakkaDone}/{_wakkaShot} lulu={_luluDone}/{_luluShot} normal={_normalDone}/{_normalShot})");
                return;
            }
            if (host.StartupPackPending || host.Game == null || host.View.Current is not { } s) return;

            if (MovieView.Instance is { IsActive: true } movie)
            {
                if (now >= _nextSkip) { movie.Skip(); _nextSkip = now + 0.35; }
                return;
            }

            if (!s.World.Battle)
            {
                if (_sinFinMode)
                {
                    if (!s.World.MapChange && !s.World.SceneLoading && now >= _nextTap)
                    {
                        host.TapUpdates(Confirm, 2);
                        _nextTap = now + 0.45;
                    }
                    return;
                }
                if (!_battleRequested && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                {
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n)
                        || !host.Game.RequestBattle(f, g, n))
                    {
                        Finish(false, "cannot request battle");
                        return;
                    }
                    _battleRequested = true;
                    Debug.Log($"ffx dmg: requested battle {f},{g},{n}");
                }
                return;
            }

            if (_battleEnteredAt < 0) { _battleEnteredAt = now; _lastUpdateAt = now; _lastSeenUpdate = s.Update; }
            if (s.Update != _lastSeenUpdate) { _lastSeenUpdate = s.Update; _lastUpdateAt = now; }
            else if (now - _lastUpdateAt > 5.0)
            {
                Finish(false, $"battle update stalled at {s.Update} for >5s (action={_action})");
                return;
            }
            var hud = BattleHudView.Current;
            var data = BattleData.Shared;
            // lane B330: the numbers' code counts what it allocates; the count that matters starts at the first
            // number's second frame, and is logged as its life ends (the first frame builds the label)
            if (hud != null)
            {
                if (!hud.CountAllocations) hud.CountAllocations = true;
                else if (_firstLife != null && !_allocOn)
                {
                    _allocOn = true; _allocStart = hud.Tally;
                }
            }

            // Log any damage numbers produced by the game on every new update.
            if (s.Effects.Numbers.Count > 0 && s.Update != _lastLoggedUpdate && hud != null)
            {
                _lastLoggedUpdate = s.Update;
                LogNumbers(s, ui, hud, data);
            }
            if (hud != null) TrackLives(s, hud, now);
            if (hud != null && _placePending) PlacePending(ui, hud);

            if (_capturing) return;

            bool livesDone = LivesDone(now);
            if (_sinFinMode && _luluDone && _wakkaDone && livesDone)
            {
                bool ok = _probeOnly || (_finNumbersSeen >= 2 && _finNumbersVisible == _finNumbersSeen && _luluShot && _wakkaShot);
                Finish(ok && LivesOk(), $"sinfin ({_look}): finNumbers={_finNumbersSeen} visible={_finNumbersVisible} luluShot={_luluShot} wakkaShot={_wakkaShot} {LivesText()}");
                return;
            }
            if (!_sinFinMode && _normalDone && livesDone)
            {
                bool ok = _probeOnly || (_normalNumbersSeen >= 1 && _normalNumbersVisible == _normalNumbersSeen && _normalShot);
                Finish(ok && LivesOk(), $"normal ({_look}): numbers={_normalNumbersSeen} visible={_normalNumbersVisible} shot={_normalShot} {LivesText()}");
                return;
            }

            // Dismiss any mid-battle dialogue boxes (e.g. Sin's Fin intro talk).
            if (s.Messages.Count > 0)
            {
                if (now >= _nextTap) { host.TapUpdates(Confirm, 2); _nextTap = now + 0.45; }
                return;
            }

            if (data.View.ActingActor != BattleView.NoActor) return;
            if (!ui.Battle.PanelOpen) return;

            if (!_dumpedBattle && now - _battleEnteredAt > 1.0)
            {
                _dumpedBattle = true;
                DumpBattle(s, data);
            }

            if (_sinFinMode) DriveSinFin(host, s, ui, data, now);
            else DriveNormal(host, s, ui, data, now);
        }

        private void DumpBattle(Snapshot s, BattleData data)
        {
            var cam = Ui.Camera;
            var world = StateView3D.Instance;
            Debug.Log($"ffx dmg: === BATTLE DUMP level={s.World.Level} update={s.Update} screen={Screen.width}x{Screen.height} cam={(cam != null ? cam.transform.position.ToString("F1") : "null")} ===");
            for (int i = 0; i < data.View.BattlerCount; i++)
            {
                var bi = data.View.Battlers[i];
                var a = BattleHudView.ActorOf(s, bi.Index);
                if (a != null && a.Model == "m113") _finIndex = bi.Index;
                string headStr = bi.HasHead ? $"head=({bi.HeadX:F1},{bi.HeadY:F1},{bi.HeadZ:F1}) feet={bi.Feet:F1}" : "no-head";
                string actorStr = "ActorOf=null";
                if (a != null)
                {
                    var bp = StateView3D.BodyPoint(a);
                    var p14 = bp + 14f * Vector3.up;
                    var vp = cam != null ? cam.WorldToViewportPoint(p14) : Vector3.zero;
                    _renderers.Clear();
                    int rc = world != null && world.Renderers(a.Slot, _renderers) ? _renderers.Count : 0;
                    string bStr = "no-bounds";
                    if (rc > 0)
                    {
                        var b = _renderers[0].bounds;
                        for (int k = 1; k < rc; k++) b.Encapsulate(_renderers[k].bounds);
                        var vc = cam != null ? cam.WorldToViewportPoint(b.center) : Vector3.zero;
                        bStr = $"renderers={rc} boundsCenter={b.center:F1} size={b.size:F1} vpCenter=({vc.x:F3},{vc.y:F3},{vc.z:F1})";
                    }
                    actorStr = $"actor slot={a.Slot} id=0x{a.Id:x} model={a.Model} drawn={a.Drawn} body={bp:F1} vp14=({vp.x:F3},{vp.y:F3},{vp.z:F1}) {bStr}";
                }
                Debug.Log($"ffx dmg: battler[{bi.Index}] slot={bi.Slot} id=0x{bi.Id:x} monster={bi.Monster} flags=0x{bi.Flags:x} {headStr} | {actorStr}");
            }
            foreach (var b in s.Battlers)
                if (b.Exists) Debug.Log($"ffx dmg: snapBattler[{b.Index}] hp={b.Hp}/{b.MaxHp} mp={b.Mp}/{b.MaxMp} dead={b.Dead}");
            if (_finIndex < 0)
            {
                foreach (var b in s.Battlers)
                    if (b.Exists && !b.Dead && b.Index >= BattleHudView.FirstMonster) { _finIndex = b.Index; break; }
            }
            Debug.Log($"ffx dmg: selected finIndex={_finIndex}");
        }

        private void LogNumbers(Snapshot s, Ui ui, BattleHudView hud, BattleData data)
        {
            var cam = Ui.Camera;
            var world = StateView3D.Instance;
            var rootLayout = ui.SafeArea?.parent?.layout ?? default;
            var safeLayout = ui.SafeArea?.layout ?? default;
            for (int i = 0; i < s.Effects.Numbers.Count; i++)
            {
                var n = s.Effects.Numbers[i];
                var a = BattleHudView.ActorOf(s, n.Battler);
                var bi = data.View.Find(n.Battler);
                string posInfo = "ActorOf=null";
                if (a != null && cam != null)
                {
                    var bp = StateView3D.BodyPoint(a);
                    var p14 = bp + 14f * Vector3.up;
                    var vp = cam.WorldToViewportPoint(p14);
                    _renderers.Clear();
                    int rc = world != null && world.Renderers(a.Slot, _renderers) ? _renderers.Count : 0;
                    string bStr = "no-bounds";
                    if (rc > 0)
                    {
                        var b = _renderers[0].bounds;
                        for (int k = 1; k < rc; k++) b.Encapsulate(_renderers[k].bounds);
                        var vc = cam.WorldToViewportPoint(b.center);
                        bStr = $"rc={rc} bCenter={b.center:F1} bSize={b.size:F1} vpC=({vc.x:F3},{vc.y:F3},{vc.z:F1})";
                    }
                    posInfo = $"slot={a.Slot} model={a.Model} body={bp:F1} vp14=({vp.x:F3},{vp.y:F3},{vp.z:F1}) {bStr}";
                }
                string popStr = "no-pop";
                bool onScreen = false, found = false, laidOut = false;
                for (int p = 0; p < hud.VisibleNumbers; p++)
                {
                    if (!hud.PopInfo(p, out int pb, out string pt, out bool pshown, out Rect pbound, out float pleft, out float ptop)) continue;
                    if (pb != n.Battler) continue;
                    found = true;
                    laidOut = IsLaidOut(pbound);
                    onScreen = InSafe(pshown, pbound, pleft, ptop, safeLayout);
                    popStr = $"pop='{pt}' shown={pshown} left={pleft:F1} top={ptop:F1} bound=({pbound.x:F1},{pbound.y:F1},{pbound.width:F1}x{pbound.height:F1}) inSafe={onScreen}{(laidOut ? "" : " (no layout yet)")}";
                    break;
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx dmg: NUM u={0} act={1} battler={2} val={3} digits={4} word=0x{5:x} col={6} style=0x{7:x} age={8}/{9} delay={10} ps2=({11},{12}) biSlot={13} | {14} | {15} | root={16:F0}x{17:F0} safe=({18:F0},{19:F0} {20:F0}x{21:F0}) ef={22}",
                    s.Update, _action, n.Battler, n.Value, n.Digits, n.Word, n.Colour, n.Style, n.Age, n.Life, n.Delay, n.X, n.Y,
                    bi?.Slot ?? -99, posInfo, popStr, rootLayout.width, rootLayout.height, safeLayout.x, safeLayout.y, safeLayout.width, safeLayout.height,
                    s.World.EventFrame));
                // lane B330: a label first shown in this frame has no layout yet (a NaN box); its place is checked at
                // the first frame it is laid out (PlacePending), so a number that leaves in a frame or two at speed
                // is still judged by where it was drawn
                bool placeLater = found && !laidOut;

                if (_sinFinMode && n.Battler == _finIndex && n.Age >= 4 && n.Age < n.Life - 4)
                {
                    if (_action == "lulu-thunder" && !_luluShot)
                    {
                        _luluShot = true;
                        _finNumbersSeen++;
                        CountPlace(onScreen, placeLater, n.Battler, PopText(n), sinFin: true);
                        StartCoroutine(Capture($"sinfin-lulu-thunder-{_look}.png", () => { _luluDone = true; ShotDone(); }));
                    }
                    else if (_action == "wakka-attack" && !_wakkaShot)
                    {
                        _wakkaShot = true;
                        _finNumbersSeen++;
                        CountPlace(onScreen, placeLater, n.Battler, PopText(n), sinFin: true);
                        StartCoroutine(Capture($"sinfin-wakka-attack-{_look}.png", () => { _wakkaDone = true; ShotDone(); }));
                    }
                }
                else if (!_sinFinMode && n.Battler >= BattleHudView.FirstMonster && n.Age >= 4 && n.Age < n.Life - 4 && !_normalShot)
                {
                    _normalShot = true;
                    _normalNumbersSeen++;
                    CountPlace(onScreen, placeLater, n.Battler, PopText(n), sinFin: false);
                    StartCoroutine(Capture($"normal-battle-damage-{_look}.png", () => { _normalDone = true; ShotDone(); }));
                }
            }
        }

        /// <summary>A label's box once the layout gave it one.</summary>
        private static bool IsLaidOut(Rect bound) => !float.IsNaN(bound.width) && !float.IsNaN(bound.height) && bound.width > 0f && bound.height > 0f;

        /// <summary>A pop wholly inside the safe area, clear of the battle's margin.</summary>
        private static bool InSafe(bool shown, Rect bound, float left, float top, Rect safe) =>
            shown && safe.width > 0
            && left >= safe.xMin + BattleLayout.Margin - 1f
            && left + Mathf.Max(1f, bound.width) <= safe.xMax - BattleLayout.Margin + 1f
            && top >= safe.yMin + BattleLayout.Margin - 1f
            && top + Mathf.Max(1f, bound.height) <= safe.yMax - BattleLayout.Margin + 1f;

        /// <summary>The text a number is drawn as (as <see cref="BattleHudView"/> shows it).</summary>
        private static string PopText(BattleNumber n)
        {
            string word = n.Word switch { 0x3a => "MP", 0x3b => "Miss", 0x3c => "Immune", 0x3d => "Overkill", _ => "" };
            return n.Digits == 0 ? word : word.Length == 0 ? n.Value.ToString() : $"{n.Value} {word}";
        }

        /// <summary>Lane B330: counts a number's place now, or at its first laid-out frame (<paramref name="later"/>).</summary>
        private void CountPlace(bool onScreen, bool later, int battler, string text, bool sinFin)
        {
            if (onScreen || !later)
            {
                if (onScreen) CountVisible(sinFin);
                return;
            }
            _placePending = true; _placePendingSinFin = sinFin; _placeBattler = battler; _placeText = text;
            Debug.Log($"ffx dmg: PLACE later battler={battler} text='{text}': the label has no layout yet");
        }

        private void CountVisible(bool sinFin)
        {
            if (sinFin) _finNumbersVisible++;
            else _normalNumbersVisible++;
        }

        /// <summary>Lane B330: the pending number's place, at the first frame its label is laid out.</summary>
        private void PlacePending(Ui ui, BattleHudView hud)
        {
            var safe = ui.SafeArea?.layout ?? default;
            for (int p = 0; p < hud.VisibleNumbers; p++)
            {
                if (!hud.PopInfo(p, out int pb, out string pt, out bool shown, out Rect bound, out float left, out float top)) continue;
                if (pb != _placeBattler || pt != _placeText || !IsLaidOut(bound)) continue;
                bool onScreen = InSafe(shown, bound, left, top, safe);
                if (onScreen) CountVisible(_placePendingSinFin);
                _placePending = false;
                Debug.Log($"ffx dmg: PLACE battler={pb} text='{pt}' left={left:F1} top={top:F1} bound=({bound.x:F1},{bound.y:F1},{bound.width:F1}x{bound.height:F1}) inSafe={onScreen}");
                return;
            }
        }

        private void ShotDone() => _shotDoneAt = Time.realtimeSinceStartupAsDouble;

        /// <summary>Lane B330: frames a number may go undrawn (a missed frame, a menu) before its life counts as over.</summary>
        private const int MissFrames = 4;

        /// <summary>
        /// Lane B330: every frame, the numbers drawn now (<see cref="BattleHudView.VisibleNumbers"/>), each matched to
        /// the life it continues by its battler, text and a drawn age that went on from where the life left it (a
        /// younger one is another number with the same text); a life ends after <see cref="MissFrames"/> frames without
        /// it and logs its real on-screen time, and how much of it was the number's own clock.
        /// </summary>
        private void TrackLives(Snapshot s, BattleHudView hud, double now)
        {
            for (int k = 0; k < _lives.Count; k++) if (!_lives[k].Closed) _lives[k].Misses++;
            int count = hud.VisibleNumbers;
            for (int i = 0; i < count; i++)
            {
                if (!hud.PopInfo(i, out int battler, out string text, out _, out _, out _, out _)) continue;
                float age = hud.PopAge(i);
                int gameAge = GameAgeOf(s, battler, text);
                Life? life = null;
                for (int k = _lives.Count - 1; k >= 0; k--)
                {
                    var c = _lives[k];
                    // Misses 0: drawn already in this frame, so this is another number with the same text. The age
                    // drawn only grows; a younger pop is another number (a copy of the last one may still be drawn)
                    if (!c.Closed && c.Misses > 0 && c.Misses <= MissFrames && c.Battler == battler && c.Text == text
                        && age >= c.AgeLast - 0.75f) { life = c; break; }
                }
                if (life == null)
                {
                    life = new Life { Battler = battler, Text = text, Number = ++_lifeCount, First = now, UpdateFirst = s.Update, UpdateAt = now, GameAgeFirst = gameAge, AgeFirst = age, AgeLast = age };
                    _lives.Add(life);
                    if (_firstLife == null) _firstLife = life;
                }
                if (s.Update != life.UpdateLast)
                {
                    life.Updates++;
                    life.MaxGapMs = Math.Max(life.MaxGapMs, (int)((now - life.UpdateAt) * 1000.0 + 0.5));
                    life.UpdateAt = now;
                }
                life.Last = now; life.UpdateLast = s.Update; life.Frames++; life.Misses = 0; life.AgeLast = age;
                if (gameAge >= 0) life.GameAgeLast = gameAge;
            }
            for (int k = 0; k < _lives.Count; k++)
            {
                var c = _lives[k];
                if (c.Closed || c.Misses <= MissFrames) continue;
                c.Closed = true;
                if (c == _firstLife) LogAlloc();
                int span = SpanMs(c), clock = ClockMs(c);
                if (span < _lingerMinMs) _shortLives++;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx dmg: LIFE n={0} battler={1} text='{2}' u={3}..{4} t={5:F3}..{6:F3} span={7}ms frames={8} clock={9}ms held={10}ms updates={11} gameAge={12}..{13} maxGap={14}ms{15}",
                    c.Number, c.Battler, c.Text, c.UpdateFirst, c.UpdateLast, c.First - _started, c.Last - _started, span, c.Frames,
                    clock, Math.Max(0, span - clock), c.Updates, c.GameAgeFirst, c.GameAgeLast, c.MaxGapMs, span < _lingerMinMs ? " SHORT" : ""));
            }
        }

        private static int SpanMs(Life life) => (int)((life.Last - life.First) * 1000 + 0.5);

        /// <summary>
        /// Lane B330: what the numbers' code allocated from the first number's second frame to its last (its label
        /// built by then): the player's allocation counter (<see cref="AllocCounter"/>) on the battle view's reading,
        /// clock and placing of numbers, frame by frame, read before this line's own text is made. A frame that made
        /// a label, set its text or hid it (a number born or gone) <c>changed</c> one; the others are <c>steady</c>,
        /// and the first of those with bytes are listed (<c>frame:bytes:number</c>: a number the game still lists reads
        /// 1000, plus its age in tenths of a clock tick).
        /// </summary>
        private void LogAlloc()
        {
            _allocOn = false;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            var a = _allocStart;
            var b = hud.Tally;
            int frames = b.Frames - a.Frames, changed = b.ChangedFrames - a.ChangedFrames, steady = b.SteadyFrames - a.SteadyFrames, busy = b.Busy - a.Busy;
            long changedBytes = b.ChangedBytes - a.ChangedBytes, steadyBytes = b.SteadyBytes - a.SteadyBytes;
            var at = new System.Text.StringBuilder();
            for (int i = 0; i < BattleHudView.BusyKept && i < b.Busy && hud.BusyFrames[i] >= a.Frames; i++)
            {
                if (at.Length != 0) at.Append(", ");
                at.Append(hud.BusyFrames[i] - a.Frames).Append(':').Append(hud.BusyBytes[i]).Append(':').Append(hud.BusyStates[i]);
            }
            Debug.Log(!AllocCounter.Available
                ? $"ffx dmg: ALLOC life=1 frames={frames} {AllocCounter.NotMeasurable}"
                : $"ffx dmg: ALLOC life=1 frames={frames} changed={changed} bytes={changedBytes} steady={steady} bytes={steadyBytes} busy={busy} at=[{at}] (the numbers' code from the number's second frame; changed: a frame that made a label, set its text or hid it; at: frame:bytes:number, 1000 while the game listed it, plus its age in tenths of a clock tick; {AllocCounter.SourceName})");
        }

        /// <summary>Lane B330: the number's own clock over its life, in ms (its drawn age, 30 ticks a second).</summary>
        private static int ClockMs(Life life) => (int)((life.AgeLast - life.AgeFirst) * (1000.0 / 30.0) + 0.5);

        /// <summary>The game's age of the newest number this pop draws (its battler and text), -1 none.</summary>
        private static int GameAgeOf(Snapshot s, int battler, string text)
        {
            int best = -1;
            for (int i = 0; i < s.Effects.Numbers.Count; i++)
            {
                var n = s.Effects.Numbers[i];
                if (n.Battler != battler || n.Age < 1 || n.Age >= n.Life || PopText(n) != text) continue;
                if (best < 0 || n.Age < best) best = n.Age;
            }
            return best;
        }

        private bool _livesStuck;

        /// <summary>Lane B330: the first number has left the screen (or never came, or stayed 6 s past the shot).</summary>
        private bool LivesDone(double now)
        {
            if (_probeOnly || _firstLife == null || _firstLife.Closed) return true;
            if (_shotDoneAt < 0 || now - _shotDoneAt < 6.0) return false;
            _livesStuck = true;
            for (int k = 0; k < _lives.Count; k++)
            {
                var c = _lives[k];
                if (!c.Closed) { c.Closed = true; c.Misses = MissFrames + 1; }
            }
            return true;
        }

        private bool LivesOk() => _probeOnly || _firstLife == null || !_livesStuck && SpanMs(_firstLife) >= _lingerMinMs;

        private string LivesText()
        {
            int closed = 0, min = int.MaxValue, max = 0;
            double sum = 0;
            for (int k = 0; k < _lives.Count; k++)
            {
                var c = _lives[k];
                if (!c.Closed) continue;
                int span = SpanMs(c);
                closed++; sum += span;
                if (span < min) min = span;
                if (span > max) max = span;
            }
            int firstClock = _firstLife != null ? ClockMs(_firstLife) : 0;
            return string.Format(CultureInfo.InvariantCulture, "lives={0} closed={1} short={2} first={3}ms clock={4}ms held={5}ms min={6}ms mean={7:F0}ms max={8}ms speed={9:F2}{10}",
                _lives.Count, closed, _shortLives, _firstLife != null ? SpanMs(_firstLife) : -1, _firstLife != null ? firstClock : -1,
                _firstLife != null ? Math.Max(0, SpanMs(_firstLife) - firstClock) : -1, closed > 0 ? min : -1,
                closed > 0 ? sum / closed : 0, max, FFXU.Runtime.Effects.RunningSpeedNow.Of(GameHost.Instance?.Game),
                _livesStuck ? " STUCK" : "");
        }

        private IEnumerator Capture(string fileName, Action onDone)
        {
            _capturing = true;
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            string path = Path.Combine(_dir, fileName);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log($"ffx dmg: saved {path}");
            _capturing = false;
            onDone();
        }

        private void DriveNormal(GameHost host, Snapshot s, Ui ui, BattleData data, double now)
        {
            if (now < _nextTap) return;
            _action = "normal-attack";
            host.TapUpdates(Confirm, 2);
            _nextTap = now + 0.55;
        }

        private void DriveSinFin(GameHost host, Snapshot s, Ui ui, BattleData data, double now)
        {
            if (now < _nextTap) return;
            var m = s.Menus;
            var cmds = ui.Battle.Commands;

            if (m.BattleTarget.Open)
            {
                if (_action == "lulu-thunder" || _action == "wakka-attack")
                {
                    if (m.BattleTarget.Character == _finIndex)
                    {
                        Debug.Log($"ffx dmg: confirming {_action} on fin battler {_finIndex}");
                        host.TapUpdates(Confirm, 2);
                        _aimRequestedFor = -1;
                        _nextTap = now + 0.65;
                        return;
                    }
                    if (_aimRequestedFor != _finIndex || now - _aimRequestedAt > 2.0)
                    {
                        _aimRequestedFor = _finIndex;
                        _aimRequestedAt = now;
                        Debug.Log($"ffx dmg: aiming at fin battler {_finIndex} (current {m.BattleTarget.Character})");
                        if (BattleData.Shared.PickTarget != null) BattleData.Shared.PickTarget(_finIndex, false);
                        else host.TapUpdates(Right, 2);
                        _nextTap = now + 0.4;
                    }
                }
                else
                {
                    host.TapUpdates(Cancel, 2);
                    _nextTap = now + 0.45;
                }
                return;
            }
            _aimRequestedFor = -1;

            int who = m.BattleCharacter;
            bool needWakka = !_wakkaDone;
            bool needLulu = !_luluDone;

            if (m.BattleDepth == 0)
            {
                if (who == Wakka && needWakka)
                {
                    _action = "wakka-attack";
                    int key = m.BattleCursor == 0 ? Confirm : Up;
                    host.TapUpdates(key, 2);
                    _nextTap = now + 0.45;
                    return;
                }
                if (who == Lulu && needLulu)
                {
                    _action = "lulu-thunder";
                    int row = FindRow(cmds, "Black Magic");
                    if (row < 0) row = FindRow(cmds, "Magic");
                    if (row < 0) row = 1;
                    int cur = cmds.Cursor;
                    int key = cur == row ? Confirm : cur < row ? Down : Up;
                    host.TapUpdates(key, 2);
                    _nextTap = now + 0.45;
                    return;
                }
                // If Wakka or Lulu is still needed and not in the active party, press L1 to switch them in.
                if ((needWakka && !IsActive(s, Wakka)) || (needLulu && !IsActive(s, Lulu)))
                {
                    _action = "switch";
                    host.TapUpdates(SwitchParty, 2);
                    _nextTap = now + 0.55;
                    return;
                }
                // Otherwise defend to pass the turn quickly without ending the fight.
                _action = "defend";
                host.TapUpdates(Defend, 2);
                _nextTap = now + 0.6;
                return;
            }

            // Depth >= 1: either Black Magic grid (find Thunder) or Switch list (find Wakka/Lulu).
            if (who == Lulu && needLulu)
            {
                int thunder = FindListCell(m, data, "Thunder");
                if (thunder >= 0)
                {
                    var list = data.View.List;
                    int cols = list.Open && list.Depth == m.BattleDepth ? Math.Max(1, list.Columns) : 1;
                    int total = list.Open && list.Depth == m.BattleDepth && list.Count > 0 ? list.Count : m.BattleIds.Length / 2;
                    int cur = list.Open && list.Depth == m.BattleDepth ? list.Cursor : m.BattleCursor;
                    int key = cur == thunder ? Confirm : CommandList.Step(cur, thunder, cols, total);
                    Debug.Log($"ffx dmg: Lulu submenu cur={cur} thunder={thunder} cols={cols} key=0x{key:x}");
                    host.TapUpdates(key, 2);
                    _nextTap = now + 0.4;
                    return;
                }
            }

            int wantBattler = needWakka && !IsActive(s, Wakka) ? Wakka : needLulu && !IsActive(s, Lulu) ? Lulu : -1;
            if (wantBattler >= 0)
            {
                int idx = FindRawId(m, wantBattler);
                if (idx >= 0)
                {
                    int cur = m.BattleCursor;
                    int key = cur == idx ? Confirm : cur < idx ? Down : Up;
                    Debug.Log($"ffx dmg: switching in battler {wantBattler} row={idx} cur={cur}");
                    host.TapUpdates(key, 2);
                    _nextTap = now + 0.45;
                    return;
                }
            }

            host.TapUpdates(Cancel, 2);
            _nextTap = now + 0.45;
        }

        private static bool IsActive(Snapshot s, int battler)
        {
            foreach (var b in s.Battlers)
                if (b.Index == battler && b.Exists && !b.Dead) return true;
            return false;
        }

        private static int FindRow(MenuList list, string contains)
        {
            for (int i = 0; i < list.ShownRows; i++)
                if (list.RowText(i).IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0) return i;
            return -1;
        }

        private static int FindRawId(Menus m, int id)
        {
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
                if ((m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8)) == id) return i;
            return -1;
        }

        private static int FindListCell(Menus m, BattleData data, string exact)
        {
            var uiText = Ui.Instance?.GameText;
            var s = GameHost.Instance?.View.Current;
            if (uiText == null || s == null) return -1;
            var list = data.View.List;
            bool known = list.Open && list.Depth == m.BattleDepth && list.Count > 0;
            int total = known ? list.Count : m.BattleIds.Length / 2;
            for (int i = 0; i < total; i++)
            {
                int id = known ? list.Cells[i].Id : (m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8));
                if (id == ListCell.Empty) continue;
                string name = BattleMenuView.RowName(s, uiText, id);
                if (string.Equals(name, exact, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void Finish(bool ok, string why)
        {
            _finish = true;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-damage-numbers: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
