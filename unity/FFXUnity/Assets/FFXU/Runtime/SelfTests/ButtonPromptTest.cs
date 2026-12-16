// FFXU (lane B29, message-text): the game's first button prompt, drawn for the keyboard and for each pad.
#nullable enable
using System;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-button-prompt --language=en --assume-focus [--prompt-shots=DIR]</c>: New Game from the title, every
    /// choice and line confirmed and every movie skipped, walking on (up) when the player has control, until a message
    /// window holds a button
    /// icon (<c>{0b:c}</c>; the first is the opening's "Go down." on the stairs). Then a picture for the keyboard, an Xbox
    /// pad and a PlayStation pad (<see cref="ButtonGlyphs.UseForTest"/>), and it passes when the drawn text names the
    /// button in each. It fails when nothing moves for 10 s, when its walk has not moved the player for 5 s, and after
    /// 400 s. <c>--prompt-line=TEXT</c> instead draws
    /// TEXT (the game's codes, e.g. <c>{09:30}{0b:32}: Go down.</c>) in a message window of the check's own at the
    /// title, through the same layout, and takes the pictures of that; with <c>--prompt-bare</c> as a plateless
    /// line (lane B403: a line that names keys among its words is then pictured with their badges, both styles),
    /// with <c>--prompt-pitched</c> in a window laid out at the game's line pitch (a blitzball list's).
    /// <c>--prompt-help</c> (lane B465) instead shows, at the title, the battle's help box and the Items page's help
    /// box with the game's own help texts that name keys (btl_txt's "Press {0b:31} at the right time!", mmain_txt's
    /// "{0b:30}: Display Status"), set as every view sets them (<see cref="MessageView.Clean"/>, then
    /// <see cref="Ui.Text"/>), and takes a picture for each look and device (<c>help-LOOK-DEVICE.png</c>); it fails
    /// when a label shows a key as <c>[X]</c> rather than a badge.
    /// </summary>
    internal sealed class ButtonPromptTest : MonoBehaviour
    {
        private const double LimitSeconds = 400;
        private static readonly PromptDevice[] Devices = { PromptDevice.Keyboard, PromptDevice.Xbox, PromptDevice.PlayStation };
        private readonly SelfTestProgress _stall = new("ButtonPrompt");
        private double _started, _nextPress, _nextTap;
        private int _shot = -1, _wait, _presses;
        private bool _bare, _pitched, _helpMode;
        private Label? _battleHelp, _menuHelp;
        private VisualElement? _menuBox;
        private const string BattleHelpLine = "{09:30}Press {0b:31} at the right time!";
        private const string MenuHelpLine = "{0b:30}: Display Status";
        private double _titleAt, _nextLog;
        private string _dir = "", _line = "";
        private string? _inject;
        private bool _pressed, _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-button-prompt")) new GameObject("Button prompt check").AddComponent<ButtonPromptTest>();
        }

        private void Start()
        {
            _started = Time.realtimeSinceStartupAsDouble + 120; // the boot
            string arg = GameSettings.Arg("prompt-shots") ?? "button-prompt";
            _dir = Path.GetFullPath(Path.IsPathRooted(arg) ? arg : Path.Combine(Paths.Data, arg));
            Directory.CreateDirectory(_dir);
            _inject = GameSettings.Arg("prompt-line");
            (_bare, _pitched) = StyleFor(Environment.GetCommandLineArgs());
            _helpMode = GameSettings.HasFlag(Environment.GetCommandLineArgs(), "prompt-help");
        }

        /// <summary>
        /// The style <c>--prompt-line</c> is drawn in: both are flags that stand alone, so a value's reader never
        /// finds them (they were read that way first: every "bare" and "pitched" still was a plate at the text's own
        /// pitch).
        /// </summary>
        internal static (bool bare, bool pitched) StyleFor(string[] args) =>
            (GameSettings.HasFlag(args, "prompt-bare"), GameSettings.HasFlag(args, "prompt-pitched"));

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > LimitSeconds) { Finish(false, $"no button prompt in {LimitSeconds:F0} s"); return; }
            if (GameHost.Instance is not { Started: true, Game: not null } host || Ui.Instance is not { } ui) return;
            if (host.View.Current is not { } s) return;
            Watch(host, ui, s, now);
            if (_done) return;
            if (_shot >= 0) { Shoot(ui, now); return; }
            // _titleAt: the last frame the title was not up (so the title has stood still since then)
            if (ui.Messages.TitleChoices.Cursor < 0 || s.World.Fading || StateView3D.Instance?.MapLevel != s.World.Level) _titleAt = now;
            // --prompt-help: the plain help labels, once the title is up
            if (_helpMode && _shot < 0 && ui.Messages.TitleChoices.Cursor >= 0 && now - _titleAt > 1)
            {
                if (!BuildHelp(ui)) { Finish(false, "no UI root for the help boxes"); return; }
                _line = BattleHelpLine; _shot = 0; _wait = 0;
                Debug.Log("ffx: button-prompt: help boxes shown");
                return;
            }
            // --prompt-line: the line drawn in FFXU's window as the game's would be (the scene itself is out of reach
            // of a check: the opening's stairs), once the title is up
            if (_inject != null && _shot < 0 && ui.Messages.TitleChoices.Cursor >= 0 && now - _titleAt > 1)
            {
                ui.Messages.TestPitched = _pitched;
                ui.Messages.ShowForTest(_inject, 64, 300, bare: _bare);
                _line = _inject; _shot = 0; _wait = 0;
                Debug.Log($"ffx: button-prompt: drawn the line {_inject}{(_bare ? " (bare)" : "")}"
                    + $"{(_pitched ? " (game pitch)" : "")}");
                return;
            }
            if (!_pressed && _presses > 0 && ui.Messages.TitleChoices.Cursor < 0) { _pressed = true; _started = now; }
            if (!_pressed)
            {
                if (ui.Messages.TitleChoices.Cursor < 0 || s.World.Fading || StateView3D.Instance?.MapLevel != s.World.Level) return;
                // a touch on New Game (as the fade check does), again every 1.5 s until the title has gone
                if (now - _titleAt < 1 || now < _nextPress || !MessageFadeTest.PressRow(ui.Messages.TitleChoices, 0)) return;
                _nextPress = now + 1.5;
                _presses++;
                Debug.Log($"ffx: button-prompt: New Game (press {_presses})");
                return;
            }
            if (Media.MovieView.Instance is { IsActive: true } movie)
            {
                if (now >= _nextTap) { movie.Skip(); _nextTap = now + 1; }
                return;
            }
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                string raw = ui.GameText.Message(s, m);
                if (!raw.Contains("{0b:")) continue;
                _line = raw;
                _shot = 0; _wait = 0;
                Debug.Log($"ffx: button-prompt: window {m.Window}: {raw.Replace('\n', ' ')}");
                return;
            }
            if (now >= _nextLog)
            {
                _nextLog = now + 10;
                Debug.Log($"ffx: button-prompt: map {s.World.Map} control {s.World.PlayerControl} messages "
                    + string.Join(",", s.Messages.ConvertAll(m => $"{m.Window}:{m.State}/{m.Mode:x}/{m.Choice}")));
            }
            // in the player's control: walk on (up, the way the opening's street leads), as a player does; a walk that
            // has not moved the player for 5 s is stuck (the game still updating is not progress then)
            if (s.World.PlayerControl && s.Messages.Count == 0)
            {
                host.Tap(0xc8, 0.2);
                return;
            }
            // the choices (first row) and the talking, as a player taps through them
            if (now >= _nextTap && s.Messages.Exists(m => m.State == 2 && ((m.Mode & 0x10) != 0 || m.Choice >= 0))
                && SelfTestInput.TapIfIdle(host, 0x1c))
            {
                _nextTap = now + 0.6;
            }
        }

        /// <summary>
        /// One stall rule for every stage: the stage and what moves in it. The overall 400 s limit stays as the last
        /// resort. A title load, a movie and the opening's scene transitions are long-wait steps with their own limits.
        /// </summary>
        private void Watch(GameHost host, Ui ui, Snapshot s, double now)
        {
            string step;
            string waiting;
            long motion = 0;
            double limit = 0;
            bool titleReady = ui.Messages.TitleChoices.Cursor >= 0 && !s.World.Fading
                && StateView3D.Instance?.MapLevel == s.World.Level;

            if (_shot >= 0)
            {
                step = $"button-prompt picture {_shot}";
                waiting = $"the {Devices[Math.Min(_shot, Devices.Length - 1)]} button labels to be drawn";
                motion = _wait;
            }
            else if (!_pressed)
            {
                if (!titleReady)
                {
                    step = "button-prompt title load";
                    waiting = "the title and its native cursor";
                    limit = SelfTestProgress.BootStallSeconds;
                }
                else
                {
                    step = "button-prompt New Game";
                    waiting = "New Game to leave the title after a touch";
                    limit = 15; // one touch every 1.5 s; a broken press fails here, not at 400 s
                }
            }
            else if (Media.MovieView.Instance is { IsActive: true })
            {
                step = "button-prompt movie";
                waiting = "the movie to skip";
                limit = 30;
            }
            else if (s.World.PlayerControl && s.Messages.Count == 0)
            {
                step = $"button-prompt walk on map {s.World.Map}";
                waiting = "the player to move or a button prompt to open";
                var at = s.Actors.Find(a => a.Player)?.Position;
                if (at is { } p)
                    motion = SelfTestProgress.Combine(
                        SelfTestProgress.Combine(Mathf.RoundToInt(p.x * 100), Mathf.RoundToInt(p.y * 100)),
                        Mathf.RoundToInt(p.z * 100));
            }
            else if (s.Messages.Count > 0)
            {
                step = $"button-prompt message on map {s.World.Map}";
                waiting = "a button prompt in a message window";
                long state = s.Messages.Count;
                foreach (var m in s.Messages)
                    state = SelfTestProgress.Combine(state,
                        SelfTestProgress.Combine(m.Window, m.State + 257 * m.Mode + 65537 * m.Choice));
                motion = state;
                limit = 30;
            }
            else
            {
                // Cutscenes without messages (e.g. map 132 znkd06 opening campfire) run longer than 30 s; watch the
                // script's EventFrame so a live cutscene keeps progressing while a frozen scene stalls in 15 s.
                step = $"button-prompt scene on map {s.World.Map}";
                waiting = "the scene to advance toward a button prompt";
                motion = SelfTestProgress.Combine(s.World.Map, s.World.EventFrame);
                limit = 15;
            }

            bool stalled = limit > 0
                ? _stall.Check(now, step, motion, limit, waiting)
                : _stall.Check(now, step, motion, waiting);
            if (stalled) Finish(false, _stall.Message);
        }

        /// <summary>
        /// Lane B465: the battle's help box (BattleMenuView's, <c>.battle-help</c>) and the Items page's
        /// (<c>.items-help</c>), each a plain label made by <see cref="Ui.Label"/>, over the lower half of the title.
        /// </summary>
        private bool BuildHelp(Ui ui)
        {
            if (ui.OverlayRoot is not { } root) return false;
            var safe = Ui.Safe(root);
            var holder = new VisualElement { name = "prompt-help-check", pickingMode = PickingMode.Ignore };
            holder.style.position = Position.Absolute;
            holder.style.left = 80;
            holder.style.bottom = 60;
            holder.style.width = 560;
            if (Resources.Load<StyleSheet>("ffxu-battle") is { } battle) holder.styleSheets.Add(battle);
            if (Resources.Load<StyleSheet>("ffxu-items") is { } items) holder.styleSheets.Add(items);
            safe.Add(holder);
            var battleBox = new VisualElement { pickingMode = PickingMode.Ignore };
            battleBox.AddToClassList("battle-help-box");
            battleBox.style.position = Position.Relative;
            battleBox.style.marginBottom = 24;
            holder.Add(battleBox);
            _battleHelp = Ui.Label(battleBox, "battle-help");
            _menuBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _menuBox.AddToClassList("items-help-box");
            holder.Add(_menuBox);
            _menuHelp = Ui.Label(_menuBox, "items-help");
            return true;
        }

        /// <summary>Lane B465: one look and device a few frames, then the picture; each label must draw badges.</summary>
        private void ShootHelp()
        {
            int count = 2 * Devices.Length;
            if (_shot >= count) { Finish(true, $"help boxes drew badges in {count} pictures"); return; }
            bool classic = _shot >= Devices.Length;
            var device = Devices[_shot % Devices.Length];
            if (_wait == 0)
            {
                Looks.LiveLook.Set(classic, "prompt-help");
                ButtonGlyphs.UseForTest(device);
                _menuBox?.EnableInClassList("items-classic", classic);
                if (_menuBox?.parent is { } holder) holder.EnableInClassList("items-classic", classic);
            }
            // as a view does at every update: the cleaned text through the shared setter
            Ui.Text(_battleHelp!, MessageView.Clean(BattleHelpLine));
            Ui.Text(_menuHelp!, MessageView.Clean(MenuHelpLine));
            if (++_wait < 8) return;
            string look = classic ? "classic" : "remastered";
            foreach (var label in new[] { _battleHelp!, _menuHelp! })
            {
                bool drawn = FFXU.Runtime.UI.Text.KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _);
                Debug.Log($"ffx: button-prompt: help {look} {device}: \"{label.text.Replace('\n', ' ')}\" "
                    + $"badges {(drawn ? boxes.Length : 0)}");
                if (!drawn || label.text.Contains("[")) { Finish(false, $"{look} {device}: [X] in \"{label.text}\""); return; }
            }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir,
                $"help-{look}-{device.ToString().ToLowerInvariant()}.png"));
            _shot++; _wait = 0;
        }

        /// <summary>One device a few frames: set it, let the window draw, take the picture, check the drawn text.</summary>
        private void Shoot(Ui ui, double now)
        {
            if (_helpMode) { ShootHelp(); return; }
            if (_shot >= Devices.Length) { Finish(true, $"\"{MessageView.Clean(_line)}\" named on {Devices.Length} devices"); return; }
            var device = Devices[_shot];
            if (_wait == 0) ButtonGlyphs.UseForTest(device);
            if (++_wait < 6) return; // the next render takes the new labels; the frame after shows them
            string drawn = _inject != null ? "(the check's window)" : ui.Messages.Body.Replace('\n', ' ');
            string plain = MessageView.Clean(_line).Replace('\n', ' ');
            Debug.Log($"ffx: button-prompt: {device}: drawn \"{drawn}\" ({plain})");
            if (plain.Contains("[?]") || !plain.Contains("[")) { Finish(false, $"{device}: no label in \"{plain}\""); return; }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"prompt-{device.ToString().ToLowerInvariant()}.png"));
            _shot++; _wait = 0;
        }

        private void Finish(bool ok, string detail)
        {
            _done = true;
            string line = $"ffx selftest: button-prompt {(ok ? "PASS" : "FAIL")}: {detail} (pictures in {_dir})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Quit(ok));
        }

        private static System.Collections.IEnumerator Quit(bool ok)
        {
            yield return new WaitForSecondsRealtime(1f);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
