#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Media;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end name-entry self-check:
    /// <list type="bullet">
    /// <item><c>--selftest-name-entry=newgame</c>: boots to title, starts a New Game through the Sphere Grid and
    /// soundtrack prompts, fast-forwards the campfire intro, walks from <c>znkd10</c> to <c>znkd14</c> and talks to
    /// the fans to open Tidus's naming modal.</item>
    /// <item><c>--selftest-name-entry --devsave=N</c> (or <c>--loadpack=PATH</c>): advances dialogue/scenes until
    /// <see cref="NameEntryView.Open"/> becomes true.</item>
    /// </list>
    /// Once open, verifies the pre-filled default name, captures <c>name-entry-default.png</c> (when
    /// <c>--name-entry-shots=DIR</c> is set), verifies live disallowed-character filtering and max-length clamping,
    /// verifies gamepad on-screen keyboard editing, sets <c>--name-entry-value=NAME</c> (default <c>Blitz</c>),
    /// captures <c>name-entry-custom.png</c>, submits, waits for the modal and menu slot <c>0xe</c> to close,
    /// and verifies <c>Snapshot.Save.Members[target].Name</c> decodes to the submitted name.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class NameEntrySelfTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        private const int FieldTalkScan = 0x2e; // C
        private const double StallSeconds = 5.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private bool _newGame, _passwordMode, _hasCustomArg;
        private string _customName = "Blitz";
        private string _expectedName = "Blitz";
        private string _lang = "";
        private uint _seq;
        private int _pageCount, _totalKeys;
        private string? _shotsDir;
        private int _phase;
        private int _target = -1;
        private int _lastLoggedMap = -1;
        private int _znkdTargetIndex;
        private int _npcStopIndex;
        private int _navStep;
        private ulong _w1InitialHash;
        private double _w1ReadyAt = -1;
        private bool _loggedActors;
        private string _defaultName = "";
        private double _started, _phaseAt, _nextTap, _progressAt = -1, _mapEnteredAt = -1;
        private bool _done, _shotDefaultDone, _shotOverLimitDone, _shotCustomDone, _walking;
        private double _titleReadyAt = -1;
        private string? _walkError;
        private readonly bool[] _arrows = new bool[4];
        private readonly List<Vector3> _npcStops = new();
        private readonly SelfTestProgress _stall = new("NameEntry");

        // Fan clusters on znkd10 in FieldPoint (Unity world) space.
        private static readonly Vector3[] Znkd10FanStops =
        {
            new(-5f, 15f, 11f),
            new(10f, 15f, 17f),
            new(-2f, 15f, -27f),
            new(-8f, 15f, -30f),
            new(11f, 15f, -22f),
            new(-9f, 15f, -16f),
            new(4f, 15f, 18f),
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-name-entry") || GameSettings.Arg("selftest-name-entry") != null)
                new GameObject("Name entry check").AddComponent<NameEntrySelfTest>();
        }

        private void Awake()
        {
            string? mode = GameSettings.Arg("selftest-name-entry");
            _newGame = string.Equals(mode, "newgame", StringComparison.OrdinalIgnoreCase);
            _passwordMode = string.Equals(mode, "password", StringComparison.OrdinalIgnoreCase);
            string? val = GameSettings.Arg("name-entry-value");
            if (!string.IsNullOrEmpty(val)) { _customName = val!; _hasCustomArg = true; }
            _shotsDir = GameSettings.Arg("name-entry-shots");
            if (!string.IsNullOrEmpty(_shotsDir) && !Path.IsPathRooted(_shotsDir))
                _shotsDir = Path.Combine(Paths.Data, _shotsDir);
            _started = Time.realtimeSinceStartupAsDouble;
            _phaseAt = _started;
        }

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var s = host.View.Current;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                Finish(false, $"timed out in phase {_phase} (map={s?.World.Map}, level={s?.World.Level}, mainMask=0x{s?.Menus.MainMask:x}, open={ui.NameEntry.Open})");
                return;
            }
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;
            if (_walkError != null) { Finish(false, _walkError); return; }

            switch (_phase)
            {
                case 0: // Reach the naming modal
                    if (ui.NameEntry.Open && ui.NameEntry.Session is { } session)
                    {
                        ReleaseArrows(game);
                        game.SetSpeed(1.0);
                        _seq = session.seq;
                        _target = session.target;
                        _lang = session.language ?? "";
                        _defaultName = session.default_name ?? "";
                        _pageCount = session.pages?.Length ?? 0;
                        _totalKeys = 0;
                        if (session.pages != null)
                            foreach (var p in session.pages)
                                _totalKeys += p?.chars?.Length ?? 0;
                        _phase = 1;
                        _phaseAt = now;
                        _progressAt = -1;
                        return;
                    }
                    if (!_walking) DriveToNameEntry(host, game, ui, s, now);
                    return;

                case 1: // Wait briefly for layout, check default name, take default screenshot
                    if (!ui.NameEntry.Open || ui.NameEntry.Session is not { } s1)
                    { Finish(false, "name entry closed before inspection"); return; }
                    if (now - _phaseAt < 0.45) return;
                    if (s1.target >= 0 && ui.NameEntry.CurrentText != _defaultName)
                    { Finish(false, $"expected default '{_defaultName}', got '{ui.NameEntry.CurrentText}'"); return; }
                    if (_shotsDir != null && !_shotDefaultDone)
                    {
                        _shotDefaultDone = true;
                        StartCoroutine(CaptureShot(Path.Combine(_shotsDir, "name-entry-default.png"), () =>
                        {
                            _phase = 2;
                            _phaseAt = Time.realtimeSinceStartupAsDouble;
                        }));
                        return;
                    }
                    _phase = 2;
                    _phaseAt = now;
                    return;

                case 2: // Verify live rules (disallowed char, over-limit cap + disabled Confirm), stage over-limit shot
                    if (!ui.NameEntry.Open || ui.NameEntry.Session is not { } s2)
                    { Finish(false, "name entry closed before editing"); return; }
                    var allowed = new NameEntryRules.AllowedSet(s2);
                    var samples = CollectSampleGlyphs(s2, 4);
                    if (samples.Count == 0)
                    { Finish(false, $"session had no allowed glyphs (lang={s2.language}, target={s2.target})"); return; }
                    string g0 = samples[0];
                    string g1 = samples.Count > 1 ? samples[1] : g0;
                    char bad = !allowed.TryResolve('@', out _) ? '@' : '\u2603';
                    // 1) Disallowed character must be stripped.
                    ui.NameEntry.SetTextForTest($"{g0}{bad}{g1}");
                    if (ui.NameEntry.CurrentText != g0 + g1)
                    { Finish(false, $"disallowed char '{bad}' was not filtered: expected '{g0 + g1}', got '{ui.NameEntry.CurrentText}'"); return; }
                    // 2) Input past max_chars is accepted up to InputCap, disables Confirm, and refuses submit.
                    int cap = NameEntryRules.InputCap(s2);
                    var pastCap = new System.Text.StringBuilder();
                    for (int i = 0; i < cap + 4; i++) pastCap.Append(g0);
                    ui.NameEntry.SetTextForTest(pastCap.ToString());
                    if (ui.NameEntry.CurrentText.Length != cap)
                    { Finish(false, $"input cap {cap} not enforced: len={ui.NameEntry.CurrentText.Length} ('{ui.NameEntry.CurrentText}')"); return; }
                    if (ui.NameEntry.CanConfirm || ui.NameEntry.ConfirmButtonEnabled || ui.NameEntry.SubmitForTest())
                    { Finish(false, $"Confirm must be disabled at cap ({ui.NameEntry.CurrentText.Length}/{s2.max_chars})"); return; }
                    // Stage a readable over-limit value (either an over-limit --name-entry-value or default + extra glyphs).
                    string overShowcase = "";
                    if (_hasCustomArg)
                    {
                        string filteredArg = NameEntryRules.FilterInput(_customName, s2, allowed, out _);
                        if (NameEntryRules.IsOverLimit(filteredArg, s2))
                            overShowcase = filteredArg;
                    }
                    if (overShowcase.Length == 0)
                    {
                        var sbOver = new System.Text.StringBuilder();
                        string seed = NameEntryRules.FilterInput(_defaultName, s2, allowed, out _);
                        sbOver.Append(seed);
                        while (sbOver.Length < s2.max_chars + 3)
                            sbOver.Append(sbOver.Length % 2 == 0 ? g0 : g1);
                        overShowcase = sbOver.ToString();
                    }
                    ui.NameEntry.SetTextForTest(overShowcase);
                    if (!NameEntryRules.IsOverLimit(ui.NameEntry.CurrentText, s2)
                        || ui.NameEntry.CanConfirm
                        || ui.NameEntry.ConfirmButtonEnabled
                        || !ui.NameEntry.OverflowVisible
                        || !ui.NameEntry.CounterIsOver
                        || ui.NameEntry.SubmitForTest())
                    {
                        Finish(false, $"over-limit state invalid for '{ui.NameEntry.CurrentText}' (max={s2.max_chars}, canConfirm={ui.NameEntry.CanConfirm}, btn={ui.NameEntry.ConfirmButtonEnabled}, overflow={ui.NameEntry.OverflowVisible})");
                        return;
                    }
                    _phase = 25;
                    _phaseAt = now;
                    return;

                case 25: // Capture over-limit screenshot, verify Backspace restores Confirm, verify OSK, set final valid name
                    if (!ui.NameEntry.Open || ui.NameEntry.Session is not { } s25)
                    { Finish(false, "name entry closed during over-limit check"); return; }
                    if (now - _phaseAt < 0.25) return;
                    if (_shotsDir != null && !_shotOverLimitDone)
                    {
                        _shotOverLimitDone = true;
                        StartCoroutine(CaptureShot(Path.Combine(_shotsDir, "name-entry-overlimit.png"), () =>
                        {
                            _phase = 26;
                            _phaseAt = Time.realtimeSinceStartupAsDouble;
                        }));
                        return;
                    }
                    _phase = 26;
                    _phaseAt = now;
                    return;

                case 26: // Verify Backspace brings over-limit back under and re-enables Confirm, verify pad OSK, set final name
                    if (!ui.NameEntry.Open || ui.NameEntry.Session is not { } s26)
                    { Finish(false, "name entry closed before backspace check"); return; }
                    var allowed26 = new NameEntryRules.AllowedSet(s26);
                    var samples26 = CollectSampleGlyphs(s26, 4);
                    string s0 = samples26[0];
                    // Backspace via pad until back at max_chars; Confirm must stay disabled until length <= max_chars.
                    int backspaceGuard = NameEntryRules.InputCap(s26) + 2;
                    while (ui.NameEntry.CurrentText.Length > s26.max_chars && backspaceGuard-- > 0)
                    {
                        if (ui.NameEntry.CanConfirm || ui.NameEntry.ConfirmButtonEnabled)
                        { Finish(false, $"Confirm enabled while still over limit ({ui.NameEntry.CurrentText.Length}/{s26.max_chars})"); return; }
                        int beforeLen = ui.NameEntry.CurrentText.Length;
                        ui.NameEntry.PadStepForTest(0, 0, east: true);
                        if (ui.NameEntry.CurrentText.Length >= beforeLen)
                        { Finish(false, $"pad backspace did not shorten '{ui.NameEntry.CurrentText}'"); return; }
                    }
                    if (!ui.NameEntry.CanConfirm || !ui.NameEntry.ConfirmButtonEnabled || ui.NameEntry.OverflowVisible)
                    { Finish(false, $"Confirm did not come back after backspace to {ui.NameEntry.CurrentText.Length}/{s26.max_chars}"); return; }
                    // 3) Gamepad OSK backspace + key typing must work.
                    ui.NameEntry.SetTextForTest(s0);
                    ui.NameEntry.PadStepForTest(0, 0, east: true);
                    if (ui.NameEntry.CurrentText.Length != 0)
                    { Finish(false, $"pad backspace failed: '{ui.NameEntry.CurrentText}'"); return; }
                    ui.NameEntry.PadStepForTest(0, 0, south: true);
                    if (ui.NameEntry.CurrentText.Length != 1)
                    { Finish(false, $"pad OSK select failed: '{ui.NameEntry.CurrentText}'"); return; }
                    // 4) Set the target custom name (trimmed to max_chars if an over-limit --name-entry-value was given).
                    string desired = _hasCustomArg
                        ? _customName
                        : (s26.target < 0
                            ? string.Concat(samples26.GetRange(0, Math.Min(3, samples26.Count)))
                            : _customName);
                    _expectedName = NameEntryRules.FilterInput(desired, s26, allowed26, out _);
                    int maxChars = NameEntryRules.MaxChars(s26);
                    if (_expectedName.Length > maxChars)
                        _expectedName = _expectedName.Substring(0, maxChars);
                    if (_expectedName.Length == 0)
                        _expectedName = string.Concat(samples26.GetRange(0, Math.Min(3, samples26.Count)));
                    ui.NameEntry.SetTextForTest(_expectedName);
                    if (ui.NameEntry.CurrentText != _expectedName || !ui.NameEntry.CanConfirm)
                    { Finish(false, $"custom value '{desired}' became '{ui.NameEntry.CurrentText}', expected '{_expectedName}'"); return; }
                    _phase = 3;
                    _phaseAt = now;
                    return;

                case 3: // Capture custom screenshot then submit
                    if (!ui.NameEntry.Open) { Finish(false, "name entry closed before submit"); return; }
                    if (now - _phaseAt < 0.25) return;
                    if (_shotsDir != null && !_shotCustomDone)
                    {
                        _shotCustomDone = true;
                        StartCoroutine(CaptureShot(Path.Combine(_shotsDir, "name-entry-custom.png"), () =>
                        {
                            if (!ui.NameEntry.SubmitForTest())
                                Finish(false, $"submit failed: {ui.NameEntry.LastError}");
                            else
                            {
                                _phase = 4;
                                _phaseAt = Time.realtimeSinceStartupAsDouble;
                            }
                        }));
                        return;
                    }
                    if (!ui.NameEntry.SubmitForTest())
                    { Finish(false, $"submit failed: {ui.NameEntry.LastError}"); return; }
                    _phase = 4;
                    _phaseAt = now;
                    return;

                case 4: // Verify modal & menu slot 0xe close and save state reflects the new name
                    if (ui.NameEntry.Open || (s.Menus.MainMask & 0x4000u) != 0)
                    {
                        if (now - _phaseAt > StallSeconds)
                            Finish(false, $"name entry stayed open {StallSeconds:F0}s after submit (open={ui.NameEntry.Open}, mainMask=0x{s.Menus.MainMask:x})");
                        return;
                    }
                    if (_target >= 0)
                    {
                        PartyMember? member = null;
                        for (int i = 0; i < s.Save.Members.Count; i++)
                            if (s.Save.Members[i].Index == _target) { member = s.Save.Members[i]; break; }
                        if (member == null)
                        { Finish(false, $"target {_target} missing from Snapshot.Save.Members"); return; }
                        string lang = MessageView.LanguageCode(s.World.Language);
                        string actual = game.DecodeText(member.Name, lang);
                        if (actual != _expectedName)
                        {
                            if (now - _phaseAt < 1.5) return;
                            Finish(false, $"target {_target} name mismatch: expected '{_expectedName}', got '{actual}'");
                            return;
                        }
                        Finish(true, $"seq={_seq} target={_target} lang={_lang} default='{_defaultName}' submitted='{_expectedName}' saveName='{actual}' map={s.World.Map} level={s.World.Level}");
                    }
                    else
                    {
                        Finish(true, $"password seq={_seq} lang={_lang} pages={_pageCount} keys={_totalKeys} submitted='{_expectedName}' closed cleanly on map={s.World.Map}");
                    }
                    return;
            }
        }

        private static List<string> CollectSampleGlyphs(NameEntrySession session, int want)
        {
            var list = new List<string>(want);
            if (session.pages == null) return list;
            foreach (var p in session.pages)
            {
                if (p?.chars == null) continue;
                foreach (string ch in p.chars)
                {
                    if (string.IsNullOrWhiteSpace(ch) || ch == "\u3000") continue;
                    if (!list.Contains(ch)) list.Add(ch);
                    if (list.Count >= want) return list;
                }
            }
            return list;
        }

        private void DriveToNameEntry(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            if (s.World.Map != _lastLoggedMap)
            {
                _lastLoggedMap = s.World.Map;
                _mapEnteredAt = now;
                _loggedActors = false;
                _npcStops.Clear();
                _npcStopIndex = 0;
                Debug.Log($"ffx selftest name-entry: entered map={s.World.Map} level={s.World.Level} story={s.World.Story} control={s.World.PlayerControl}");
            }
            if (CheckProgressStall(s, now)) return;

            if (_passwordMode)
            {
                DrivePassword(host, game, ui, s, now);
                return;
            }

            bool onTitle = s.World.Map == PcMenuRouting.TitleMap
                || (s.World.Map == 0 && s.World.Level.Contains("titl", StringComparison.OrdinalIgnoreCase));
            if (MovieView.Instance is { } movie && movie.Playback.playing && !movie.Playback.ended)
            {
                _progressAt = now;
                if (now >= _nextTap)
                {
                    _nextTap = now + 0.5;
                    movie.Skip();
                    Debug.Log($"ffx selftest name-entry: skipped movie on map={s.World.Map}");
                }
                return;
            }
            if (_newGame && onTitle)
            {
                if (ui.Messages.TitleChoices.Cursor >= 0 && StateView3D.Instance?.MapLevel == s.World.Level && !s.World.Fading)
                {
                    if (_titleReadyAt < 0) _titleReadyAt = now;
                    if (now - _titleReadyAt >= 0.5 && now >= _nextTap && PressRow0(ui.Messages.TitleChoices))
                    {
                        _nextTap = now + 1.2;
                        Debug.Log($"ffx selftest name-entry: New Game pressed (map={s.World.Map} level={s.World.Level})");
                    }
                    return;
                }
                if (now >= _nextTap)
                {
                    if (ui.Messages.Choices is { Cursor: >= 0 } choices && PressRow0(choices))
                    {
                        _nextTap = now + 0.8;
                        Debug.Log($"ffx selftest name-entry: title choice clicked (map={s.World.Map} body='{ui.Messages.Body.Replace('\n', ' ')}')");
                    }
                    else if (s.Messages.Exists(m => m.State != 0 && m.Choice >= 0 && m.Text.Length > 0)
                        && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                    {
                        _nextTap = now + 0.8;
                        Debug.Log($"ffx selftest name-entry: title sub-choice confirmed (map={s.World.Map})");
                    }
                }
                return;
            }

            // Fast-forward non-playable intro/cutscenes so reaching the naming moment stays quick.
            if (!s.World.PlayerControl && !s.World.Battle && !onTitle
                && s.World.Map != OpeningView.ProjectLogoMap)
            {
                ReleaseArrows(game);
                if (Math.Abs(game.Speed - 8.0) > 1e-6) game.SetSpeed(8.0);
                if (now >= _nextTap && HasWaitingPlainMessage(s) && SelfTestInput.TapIfIdle(host, ConfirmScan, 1))
                {
                    _nextTap = now + 0.35;
                }
                return;
            }

            if (s.World.PlayerControl && _newGame && !s.World.MapChange && !s.World.SceneLoading)
            {
                if (s.World.Level.Contains("znkd10", StringComparison.OrdinalIgnoreCase)
                    && StateView3D.Instance?.MapLevel == s.World.Level)
                {
                    if (_znkdTargetIndex >= Znkd10FanStops.Length)
                    {
                        Finish(false, $"visited all {Znkd10FanStops.Length} znkd10 fan stops without opening name entry (story={s.World.Story})");
                        return;
                    }
                    game.SetSpeed(2.0);
                    _walking = true;
                    var dest = Znkd10FanStops[_znkdTargetIndex++];
                    StartCoroutine(WalkToPoint(host, dest, _znkdTargetIndex));
                    return;
                }
                if (s.World.Level.Contains("znkd14", StringComparison.OrdinalIgnoreCase))
                {
                    game.SetSpeed(2.0);
                    // Walk forward along the highway toward the fans/kids and tap talk.
                    Hold(host, 0, true);
                    if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
                    {
                        _nextTap = now + 0.35;
                    }
                }
            }
        }

        private static ulong BytesHash(byte[] bytes)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < bytes.Length; i++) h = (h ^ bytes[i]) * 1099511628211UL;
            return h;
        }

        private void DrivePassword(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            // hiku2100 (map 382): wait for help line (window 1) -> Down until help changes (Input) -> Confirm -> Confirm note (window 0).
            if (s.World.Map == 382)
            {
                ReleaseArrows(game);
                if (Math.Abs(game.Speed - 1.0) > 1e-6) game.SetSpeed(1.0);
                if (!s.World.Level.Contains("hiku21", StringComparison.OrdinalIgnoreCase)) return;

                byte[]? w0 = null, w1 = null;
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State != 2 || m.Text.Length == 0) continue;
                    if (m.Window == 0) w0 = m.Text;
                    else if (m.Window == 1) w1 = m.Text;
                }

                if (w0 != null && now >= _nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    _nextTap = now + 0.5;
                    Debug.Log("ffx selftest name-entry: hiku2100 Confirm password note (w0)");
                    return;
                }

                if (_navStep == 0)
                {
                    if (w1 == null) return;
                    if (_w1ReadyAt < 0)
                    {
                        _w1ReadyAt = now;
                        _w1InitialHash = BytesHash(w1);
                        Debug.Log($"ffx selftest name-entry: hiku2100 ready (w1 len={w1.Length})");
                        return;
                    }
                    if (now - _w1ReadyAt < 0.45) return;
                    if (!SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2)) return;
                    _navStep = 1;
                    _nextTap = now + 0.55;
                    Debug.Log("ffx selftest name-entry: hiku2100 Down -> Input");
                    return;
                }
                if (_navStep == 1)
                {
                    if (w1 != null && BytesHash(w1) != _w1InitialHash)
                    {
                        _navStep = 2;
                        _nextTap = now + 0.35;
                        Debug.Log($"ffx selftest name-entry: hiku2100 help changed (w1 len={w1.Length})");
                        return;
                    }
                    if (now >= _nextTap && SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2))
                    {
                        _nextTap = now + 0.55;
                        Debug.Log("ffx selftest name-entry: hiku2100 retry Down -> Input");
                    }
                    return;
                }
                if (_navStep == 2 && now >= _nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    _navStep = 3;
                    _nextTap = now + 0.6;
                    Debug.Log("ffx selftest name-entry: hiku2100 Confirm Input");
                    return;
                }
                return;
            }

            // On non-bridge maps (e.g. sins00 map 322): use the Save Sphere -> row 1 ("Board airship").
            if (s.World.Map != 194 && s.World.Map != 255 && s.World.Map != 374)
            {
                // If the Save Sphere choice menu is open, pick row 1 ("Board airship").
                if (ui.Messages.Choices is { Cursor: >= 0 } choices && now >= _nextTap)
                {
                    if (PressRow(choices, 1))
                    {
                        _nextTap = now + 1.2;
                        Debug.Log("ffx selftest name-entry: clicked Save Sphere row-1 (Board airship)");
                        return;
                    }
                }
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State == 2 && m.Window == 2 && m.Text.Length > 0)
                    {
                        if (now >= _nextTap)
                        {
                            if (_navStep == 0)
                            {
                                if (SelfTestInput.TapIfIdle(host, ScanCode.Of(Key.DownArrow)!.Value, 2))
                                {
                                    _navStep = 1;
                                    _nextTap = now + 0.35;
                                    Debug.Log("ffx selftest name-entry: Save Sphere Down -> Board airship");
                                }
                            }
                            else
                            {
                                if (SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                                {
                                    _navStep = 0;
                                    _nextTap = now + 1.0;
                                    Debug.Log("ffx selftest name-entry: Save Sphere Confirm Board airship");
                                }
                            }
                        }
                        return;
                    }
                }
                if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading) return;
                if (StateView3D.Instance?.MapLevel != s.World.Level) return;
                if (!_loggedActors && PlayerAt(s, out var spPlayer))
                {
                    _loggedActors = true;
                    foreach (var a in s.Actors)
                    {
                        if (a.Kind == 5)
                        {
                            var pos = GameStateView.FieldPoint(a.Position);
                            Debug.Log($"ffx selftest name-entry: save sphere id={a.Id} pos={pos:F1} dist={Flat(pos - spPlayer).magnitude:F1}");
                            _npcStops.Add(pos);
                        }
                    }
                }
                if (_npcStopIndex < _npcStops.Count)
                {
                    game.SetSpeed(1.5);
                    _walking = true;
                    var dest = _npcStops[_npcStopIndex++];
                    StartCoroutine(WalkToPoint(host, dest, _npcStopIndex));
                }
                else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
                {
                    _nextTap = now + 0.45;
                }
                return;
            }

            // On hiku0800 (map 194): walk ONLY to Cid (id=8449, kind=2) and talk to open hiku2100 (map 382).
            if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading)
            {
                if (!s.World.MapChange && !s.World.SceneLoading && now >= _nextTap && HasWaitingPlainMessage(s)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 1))
                {
                    _nextTap = now + 0.35;
                }
                return;
            }
            if (StateView3D.Instance?.MapLevel != s.World.Level) return;

            if (!_loggedActors && PlayerAt(s, out var playerPos))
            {
                _loggedActors = true;
                _navStep = 0;
                var candidates = new List<(float Dist, Vector3 Pos, int Kind, int Id)>();
                foreach (var a in s.Actors)
                {
                    if (a.Kind != 2) continue;
                    var pos = GameStateView.FieldPoint(a.Position);
                    float d = Flat(pos - playerPos).magnitude;
                    if (d > 0.5f && d < 260f) candidates.Add((d, pos, a.Kind, a.Id));
                }
                candidates.Sort((a, b) => (a.Id == 8449 ? -1 : b.Id == 8449 ? 1 : a.Dist.CompareTo(b.Dist)));
                foreach (var c in candidates)
                {
                    Debug.Log($"ffx selftest name-entry: hiku0800 npc kind={c.Kind} id={c.Id} pos={c.Pos:F1} dist={c.Dist:F1}");
                    _npcStops.Add(c.Pos);
                }
            }

            if (_npcStopIndex < _npcStops.Count)
            {
                game.SetSpeed(1.5);
                _walking = true;
                var dest = _npcStops[_npcStopIndex++];
                StartCoroutine(WalkToPoint(host, dest, _npcStopIndex));
            }
            else if (now >= _nextTap && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
            {
                _nextTap = now + 0.45;
            }
        }

        private static bool PressRow0(MenuList list) => PressRow(list, 0);

        private static bool PressRow(MenuList list, int row)
        {
            var element = list.Root.Q($"row-{row}");
            if (element == null || element.worldBound.width < 1) return false;
            var at = element.worldBound.center;
            var touch = new Touch { fingerId = 0, phase = UnityEngine.TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
            using (var down = PointerDownEvent.GetPooled(touch, default)) { down.target = element; element.SendEvent(down); }
            touch.phase = UnityEngine.TouchPhase.Ended;
            using (var up = PointerUpEvent.GetPooled(touch, default)) { up.target = element; element.SendEvent(up); }
            return true;
        }

        private IEnumerator WalkToPoint(GameHost host, Vector3 goal, int stopNumber, bool tapTalk = true)
        {
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            if (data?.Walk == null || !PlayerAt(s0, out var start))
            { _walkError = $"{from} (map {s0.World.Map}) has no walkmesh or player"; _walking = false; yield break; }

            var way = Route(data.Walk, start, goal);
            if (way.Count == 0) { _walkError = $"no walk route to {goal:F0}"; _walking = false; yield break; }
            Debug.Log($"ffx selftest name-entry: walk stop {stopNumber} from={start:F0} to={goal:F0} way={way.Count} story={s0.World.Story}");

            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble, nextTalk = progressed + 0.25, arrivedAt = -1;
            bool flipped = false;
            while (!_done && host.View.Current is { } s)
            {
                if (s.World.Level != from || s.World.MapChange) break;
                if (Ui.Instance?.NameEntry.Open == true) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p)) { Steer(host, Vector3.zero, side); break; }
                if (tapTalk && now >= nextTalk && SelfTestInput.TapIfIdle(host, FieldTalkScan, 2))
                {
                    nextTalk = now + 0.35;
                }
                float distToGoal = Flat(goal - p).magnitude;
                if (distToGoal < 10f)
                {
                    if (arrivedAt < 0) arrivedAt = now;
                    if (now - arrivedAt > 1.2) break;
                    Steer(host, Flat(goal - p), side);
                    yield return null;
                    continue;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = distToGoal + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (!flipped && now - progressed > 2.0) { flipped = true; side = -side; best = float.MaxValue; progressed = now; }
                else if (now - progressed > StallSeconds)
                {
                    Debug.Log($"ffx selftest name-entry: stop {stopNumber} blocked at {p:F0} (dist={distToGoal:F1}), advancing");
                    break;
                }
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
            _progressAt = -1;
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = GameStateView.FieldPoint(a.Position); return true; }
            position = Vector3.zero;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private void ReleaseArrows(Interop.FfxGame game)
        {
            for (int i = 0; i < _arrows.Length; i++)
            {
                if (!_arrows[i]) continue;
                _arrows[i] = false;
                if (ScanCode.Of(Arrows[i]) is int scan) game.ScanInput(scan, false);
            }
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        private static bool HasWaitingPlainMessage(Snapshot s)
        {
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 2 && (m.Mode & 0x10) != 0 && (m.Mode & 0x22) == 0 && m.Choice < 0 && m.Text.Length > 0)
                    return true;
            }
            return false;
        }

        private bool CheckProgressStall(Snapshot s, double now)
        {
            if (s.World.Battle) { _progressAt = now; return false; }
            ulong h = 14695981039346656037UL;
            h = (h ^ s.World.Map) * 1099511628211UL;
            h = (h ^ s.World.Story) * 1099511628211UL;
            h = (h ^ (s.World.PlayerControl ? 1UL : 0UL)) * 1099511628211UL;
            h = (h ^ s.Menus.MainMask) * 1099511628211UL;
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                h = (h ^ (ulong)(int)Math.Round(a.Position.x * 2)) * 1099511628211UL;
                h = (h ^ (ulong)(int)Math.Round(a.Position.z * 2)) * 1099511628211UL;
            }
            bool hasOpenMsg = false;
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 0) continue;
                hasOpenMsg = true;
                h = (h ^ m.Window) * 1099511628211UL;
                h = (h ^ m.State) * 1099511628211UL;
                h = (h ^ m.Mode) * 1099511628211UL;
                h = (h ^ (ulong)(ushort)m.Choice) * 1099511628211UL;
                h = (h ^ (ulong)m.Text.Length) * 1099511628211UL;
                if (m.Text.Length > 0)
                {
                    h = (h ^ m.Text[0]) * 1099511628211UL;
                    h = (h ^ m.Text[m.Text.Length - 1]) * 1099511628211UL;
                }
            }
            // Only count EventFrame during non-interactive cutscene playback with no open dialogue,
            // so a stuck dialogue box or idle field state still trips the 5s stall check.
            if (!hasOpenMsg && !s.World.PlayerControl && s.World.Map != PcMenuRouting.TitleMap && s.World.Map != 0)
                h = (h ^ s.World.EventFrame) * 1099511628211UL;
            bool longLoad = s.World.Map == OpeningView.ProjectLogoMap || s.World.Map == PcMenuRouting.TitleMap || s.World.Map == 0;
            string step = $"name-entry map {s.World.Map}";
            Func<string> waiting = () =>
            {
                var msgInfo = new System.Text.StringBuilder();
                for (int i = 0; i < s.Messages.Count; i++)
                {
                    var m = s.Messages[i];
                    if (m.State != 0) msgInfo.Append($"[w{m.Window}:st={m.State},md={m.Mode:x},ch={m.Choice},len={m.Text.Length}]");
                }
                return $"name entry progress (map={s.World.Map}, level={s.World.Level}, story={s.World.Story}, control={s.World.PlayerControl}, fading={s.World.Fading}, mainMask=0x{s.Menus.MainMask:x}, msgs={msgInfo})";
            };
            bool stalled = longLoad
                ? _stall.Check(now, step, unchecked((long)h), 12, waiting)
                : _stall.Check(now, step, unchecked((long)h), waiting);
            if (!stalled) return false;
            Finish(false, _stall.Message);
            return true;
        }

        private IEnumerator CaptureShot(string path, Action onDone)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest name-entry: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
            onDone();
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            if (GameHost.Instance?.Game is { } g) ReleaseArrows(g);
            Debug.Log($"ffx selftest name-entry: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
