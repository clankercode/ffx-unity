#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end name-entry self-check:
    /// <list type="bullet">
    /// <item><c>--selftest-name-entry=newgame</c>: boots to title, starts a New Game through the Sphere Grid and
    /// soundtrack prompts, advances to <c>znkd10</c>, walks toward the kids to open Tidus's naming modal.</item>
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

        private bool _newGame;
        private string _customName = "Blitz";
        private string? _shotsDir;
        private int _phase;
        private int _target = -1;
        private string _defaultName = "";
        private double _started, _phaseAt, _nextTap, _progressAt = -1;
        private ulong _lastProgressKey;
        private bool _done, _shotDefaultDone, _shotCustomDone, _holdingUp;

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
            string? val = GameSettings.Arg("name-entry-value");
            if (!string.IsNullOrEmpty(val)) _customName = val!;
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
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out in phase {_phase} (map={s?.World.Map}, level={s?.World.Level}, mainMask=0x{s?.Menus.MainMask:x}, open={ui.NameEntry.Open})");
                return;
            }
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;

            switch (_phase)
            {
                case 0: // Reach the naming modal
                    if (ui.NameEntry.Open && ui.NameEntry.Session is { } session)
                    {
                        ReleaseWalk(game);
                        game.SetSpeed(1.0);
                        _target = session.target;
                        _defaultName = session.default_name ?? "";
                        _phase = 1;
                        _phaseAt = now;
                        _progressAt = -1;
                        return;
                    }
                    DriveToNameEntry(host, game, s, now);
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

                case 2: // Verify live rules (disallowed char, max length, gamepad OSK) and set custom name
                    if (!ui.NameEntry.Open || ui.NameEntry.Session is not { } s2)
                    { Finish(false, "name entry closed before editing"); return; }
                    // 1) Disallowed character '@' must be stripped.
                    ui.NameEntry.SetTextForTest("Ti@dus");
                    if (ui.NameEntry.CurrentText != "Tidus")
                    { Finish(false, $"disallowed char '@' was not filtered: '{ui.NameEntry.CurrentText}'"); return; }
                    // 2) Length limit must clamp cleanly.
                    ui.NameEntry.SetTextForTest("ABCDEFGHIJKLMNOP");
                    if (ui.NameEntry.CurrentText.Length != s2.max_chars)
                    { Finish(false, $"max_chars {s2.max_chars} not enforced: len={ui.NameEntry.CurrentText.Length} ('{ui.NameEntry.CurrentText}')"); return; }
                    // 3) Gamepad OSK backspace + key typing must work.
                    ui.NameEntry.SetTextForTest("A");
                    ui.NameEntry.PadStepForTest(0, 0, east: true);
                    if (ui.NameEntry.CurrentText.Length != 0)
                    { Finish(false, $"pad backspace failed: '{ui.NameEntry.CurrentText}'"); return; }
                    ui.NameEntry.PadStepForTest(0, 0, south: true);
                    if (ui.NameEntry.CurrentText.Length != 1)
                    { Finish(false, $"pad OSK select failed: '{ui.NameEntry.CurrentText}'"); return; }
                    // 4) Set the target custom name.
                    ui.NameEntry.SetTextForTest(_customName);
                    if (ui.NameEntry.CurrentText != _customName)
                    { Finish(false, $"custom name '{_customName}' became '{ui.NameEntry.CurrentText}'"); return; }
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
                        string actual = game.DecodeText(lang, member.Name);
                        if (actual != _customName)
                        {
                            if (now - _phaseAt < 1.0) return; // allow 1 snapshot for save update propagation
                            Finish(false, $"target {_target} name mismatch: expected '{_customName}', got '{actual}'");
                            return;
                        }
                        Finish(true, $"target={_target} default='{_defaultName}' submitted='{_customName}' saveName='{actual}' map={s.World.Map} level={s.World.Level}");
                    }
                    else
                    {
                        Finish(true, $"password submitted='{_customName}' closed cleanly on map={s.World.Map}");
                    }
                    return;
            }
        }

        private void DriveToNameEntry(GameHost host, Interop.FfxGame game, Snapshot s, double now)
        {
            if (CheckProgressStall(s, now)) return;

            if (_newGame && s.World.Map == PcMenuRouting.TitleMap)
            {
                if (now >= _nextTap && HasOpenMessage(s))
                {
                    _nextTap = now + 0.45;
                    host.TapUpdates(ConfirmScan, 2);
                }
                return;
            }

            // Fast-forward non-playable intro/cutscenes so reaching the naming moment stays quick.
            if (!s.World.PlayerControl && !s.World.Battle && s.World.Map != PcMenuRouting.TitleMap
                && s.World.Map != OpeningView.ProjectLogoMap)
            {
                ReleaseWalk(game);
                if (Math.Abs(game.Speed - 4.0) > 1e-6) game.SetSpeed(4.0);
                if (now >= _nextTap && HasOpenMessage(s))
                {
                    _nextTap = now + 0.3;
                    host.TapUpdates(ConfirmScan, 1);
                }
                return;
            }

            if (s.World.PlayerControl && _newGame && s.World.Level.Contains("znkd10", StringComparison.OrdinalIgnoreCase))
            {
                if (Math.Abs(game.Speed - 2.0) > 1e-6) game.SetSpeed(2.0);
                // Walk forward toward the fans/kids on the Zanarkand highway and tap talk.
                HoldWalk(game, true);
                if (now >= _nextTap)
                {
                    _nextTap = now + 0.4;
                    host.TapUpdates(FieldTalkScan, 2);
                }
            }
        }

        private void HoldWalk(Interop.FfxGame game, bool down)
        {
            if (_holdingUp == down) return;
            _holdingUp = down;
            if (ScanCode.Of(Key.UpArrow) is int scan) game.ScanInput(scan, down);
        }

        private void ReleaseWalk(Interop.FfxGame game) => HoldWalk(game, false);

        private static bool HasOpenMessage(Snapshot s)
        {
            for (int i = 0; i < s.Messages.Count; i++)
                if (s.Messages[i].State == 2 && s.Messages[i].Text.Length > 0) return true;
            return false;
        }

        private bool CheckProgressStall(Snapshot s, double now)
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ s.World.Map) * 1099511628211UL;
            h = (h ^ s.World.Story) * 1099511628211UL;
            h = (h ^ s.World.EventFrame) * 1099511628211UL;
            h = (h ^ s.Menus.MainMask) * 1099511628211UL;
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (a.Kind == 0 && a.Id == 1)
                {
                    h = (h ^ (ulong)(int)Math.Round(a.Position.x * 2)) * 1099511628211UL;
                    h = (h ^ (ulong)(int)Math.Round(a.Position.z * 2)) * 1099511628211UL;
                    break;
                }
            }
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 0) continue;
                h = (h ^ m.Window) * 1099511628211UL;
                h = (h ^ m.State) * 1099511628211UL;
                h = (h ^ (ulong)m.Text.Length) * 1099511628211UL;
            }
            if (_progressAt < 0 || h != _lastProgressKey)
            {
                _lastProgressKey = h;
                _progressAt = now;
                return false;
            }
            // Allow up to 8s on title boot / scene fade transitions, 5s otherwise.
            double limit = s.World.Map == OpeningView.ProjectLogoMap || s.World.Map == PcMenuRouting.TitleMap ? 12.0 : StallSeconds;
            if (now - _progressAt <= limit) return false;
            Finish(false, $"no progress for {limit:F0}s waiting for name entry (map={s.World.Map}, level={s.World.Level}, story={s.World.Story}, control={s.World.PlayerControl}, mainMask=0x{s.Menus.MainMask:x})");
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
            if (GameHost.Instance?.Game is { } g) ReleaseWalk(g);
            Debug.Log($"ffx selftest name-entry: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
