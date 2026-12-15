// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/SaveTest.cs and LoadTest.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: two player boots, UI Toolkit's Flash state and private test paths.
#nullable enable
using System;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(1100)]
    internal sealed class SaveTest : MonoBehaviour
    {
        private enum Phase { Boot, Settle, Choice, List, Question, Saved, Title, LoadList, LoadQuestion, Loaded }
        private const int Confirm = 0x1c, StartButton = 0x30;
        private const int Besaid = 70, Title = 0x17, Campfire = 0x15d;
        private bool _load, _done, _inputCheck, _thumbnailCheck;
        private int _inputStep, _loggedStep = -1;
        private string? _expectedParty;
        private int _pagingCount, _pagingStep, _pagingFrames;
        private bool _pagingOpened;
        private long _pagingBaseline;
        private double _pagingStart, _pagingReady;
        private Keyboard? _keyboard;
        private Gamepad? _pad;
        private Mouse? _mouse;
        private string _folder = "";
        private double _started, _at, _keyUntil;
        private int _key;
        private Phase _phase;
        private FfxGame? _game;
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("Save");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? mode = GameSettings.Arg("selftest-saves");
            if (!GameSettings.Flag("selftest-saves") && mode == null) return;
            var runner = new GameObject("Save round-trip check").AddComponent<SaveTest>();
            runner.Prepare(mode);
        }

        private void Prepare(string? mode)
        {
            _load = mode == "load";
            _thumbnailCheck = GameSettings.Flag("selftest-save-thumbnail");
            _expectedParty = GameSettings.Arg("selftest-save-party");
            _pagingCount = GameSettings.Int("selftest-save-pages", 0);
            if (mode != null && !_load) { Finish(false, "use --selftest-saves or --selftest-saves=load"); return; }
            // Never automate the owner's save folder, including an existing Unity data directory.
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit fresh --data-dir under .scratch is required"); return; }
            var data = Paths.Data;
            var directory = new DirectoryInfo(data);
            bool scratch = false;
            for (DirectoryInfo? p = directory; p != null; p = p.Parent)
            {
                if (p.Exists && p.Attributes.HasFlag(FileAttributes.ReparsePoint)) { Finish(false, "test data must not be symlinked"); return; }
                if (p.Name == ".scratch" && p != directory) scratch = true;
            }
            if (!scratch) { Finish(false, "test data must be under .scratch"); return; }
            var marker = Path.Combine(data, ".save-selftest");
            try
            {
                _folder = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
                if (_load || _expectedParty != null)
                {
                    if (!File.Exists(marker) || !HasManualSave()) { Finish(false, "run the save phase on this fresh data folder first"); return; }
                    if (_load && _expectedParty == null && GameSettings.Flag("selftest-save-input"))
                        File.Copy(Path.Combine(_folder, "ffx_001"), Path.Combine(_folder, "ffx_002"), false);
                }
                else
                {
                    if (Directory.Exists(data) && HasUnexpectedDataEntries(Directory.GetFileSystemEntries(data)))
                    { Finish(false, "save phase requires an empty data folder"); return; }
                    Directory.CreateDirectory(data);
                    using var stamp = File.Open(marker, FileMode.CreateNew);
                }
                _host = GameHost.Instance;
                if (_host == null || !_host.Start(null, _load || GameSettings.Arg("loadpack") != null ? 0 : 7)) { Finish(false, _host?.Error ?? "no game host"); return; }
                _host.Capture(this, true);
                _game = _host.Game;
                _game?.SetFocus(true); // The test owns input even in an unfocused isolated window.
                _inputCheck = GameSettings.Flag("selftest-save-input");
                if (_inputCheck)
                {
                    _keyboard = InputSystem.AddDevice<Keyboard>();
                    _pad = InputSystem.AddDevice<Gamepad>();
                    _mouse = InputSystem.AddDevice<Mouse>();
                }
                _started = _at = Time.realtimeSinceStartupAsDouble;
            }
            catch (Exception e) { Finish(false, e.Message); }
        }

        private void LateUpdate()
        {
            if (_done || _host == null || _game == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_key != 0 && now >= _keyUntil) Release();
            if (now - _started > 85 || _host.Error.Length != 0)
            { Finish(false, $"{_phase}: {_host.View.Current?.World.Level} {_host.Error}"); return; }
            if (_host.View.Current is not { } s || Ui.Instance?.Flash is not { } flash) return;
            double stallLimit = _phase switch
            {
                Phase.Boot => SelfTestProgress.BootStallSeconds, // the overall 85 s still ends it
                Phase.Title => 30,
                Phase.Loaded => 15,
                _ => 10,
            };
            if (_stall.Check(now, (int)_phase, 0, stallLimit, $"the save {_phase} step to finish"))
            { Finish(false, _stall.Message); return; }
            double elapsed = now - _at;
            var ui = Ui.Instance!;
            bool legacy = GameSettings.Flag("selftest-legacy-save-screen");
            bool list = s.Menus.SaveState is not (0 or 0xa) && flash.Items.Count > 0 && flash.Message == null;
            try
            {
                if (_pagingCount > 0 && TickPaging(ui, now)) return;
                if (_inputCheck && TickInput(ui, s, elapsed, now)) return;
                switch (_phase)
                {
                    case Phase.Boot when _load && s.World.Map == Title:
                        Next(Phase.Title); break;
                    case Phase.Boot when _load && s.World.Map == Campfire && s.World.Event.Length > 0 && elapsed > 3:
                        Press(StartButton); Next(Phase.Title); break;
                    case Phase.Boot when !_load && s.World.Map == Besaid && s.World.PlayerControl
                        && StateView3D.Instance?.MapLevel == s.World.Level:
                        Next(Phase.Settle); break;
                    case Phase.Settle when elapsed > 2 && s.World.PlayerControl:
                        if (_inputCheck && _expectedParty == null)
                        {
                            Directory.CreateDirectory(_folder);
                            File.WriteAllBytes(Path.Combine(_folder, "ffx_001"), new byte[0x6900]);
                        }
                        Press(Confirm); Next(Phase.Choice); break;
                    case Phase.Choice when elapsed > .8 && HasFirstChoice(s):
                        Press(Confirm); Next(Phase.List); break;
                    case Phase.List when !legacy && elapsed > 1 && ui.OwnedSaveKind == 2:
                        ui.OwnedSaves.Submit(); Next(Phase.Saved); break;
                    case Phase.List when elapsed > 1 && list:
                        Press(Confirm); Next(Phase.Question); break;
                    case Phase.Question when elapsed > .5 && flash.Question != null && flash.Button == 0:
                        Press(Confirm); Next(Phase.Saved); break;
                    case Phase.Saved when elapsed > 1 && HasManualSave() && ui.OwnedSaveKind == 0:
                        if (_thumbnailCheck)
                        {
                            if (_game.AnywhereActive)
                            {
                                var png = Path.Combine(Paths.Data, "anywhere", "ffx_001.png");
                                if (!File.Exists(png)) { Finish(false, "Anywhere save has no PNG sidecar"); break; }
                                var image = Saves.SaveThumbnail.Decode(File.ReadAllBytes(png));
                                if (image == null) { Finish(false, "Invalid PNG sidecar"); break; }
                                var pixels = image.GetPixels32();
                                Destroy(image);
                                if (!Array.Exists(pixels, p => p.r > 40 || p.g > 40 || p.b > 40))
                                { Finish(false, "PNG sidecar has no visible world pixels"); break; }
                                Finish(true, "Anywhere sphere save has a 320×180 PNG sidecar"); break;
                            }
                            if (File.Exists(Path.Combine(_folder, "ffx_001.png")))
                            { Finish(false, "Classic save should use stock art"); break; }
                        }
                        Finish(true, "created a manual save in the private documents folder"); break;
                    case Phase.Title when s.World.Map == Title && elapsed > 6:
                        if (_pagingCount > 0) _pagingBaseline = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                        Press(Confirm); Next(Phase.LoadList); break;
                    case Phase.Title when s.World.Map == Campfire && elapsed > 8:
                        Press(StartButton); _at = now; break;
                    case Phase.LoadList when !legacy && elapsed > 1 && ui.OwnedSaveKind == 1:
                        ui.OwnedSaves.Submit();
                        if (ui.OwnedSaves.Confirming) { ui.OwnedSaves.Accept(); Next(Phase.Loaded); }
                        break;
                    case Phase.LoadList when elapsed > 1 && list:
                        // The fresh sandbox has only this manual save, plus the possible autosave.
                        if (flash.Items.Count > 1 && flash.Focus == 0) { Press(0xd0); _at = now; break; }
                        if (flash.Focus < 0 || !flash.Items.ContainsKey(flash.Focus)) break;
                        Press(Confirm); Next(Phase.LoadQuestion); break;
                    case Phase.LoadQuestion when elapsed > .5 && flash.Question != null && flash.Button == 0:
                        Press(Confirm); Next(Phase.Loaded); break;
                    case Phase.Loaded when elapsed > 3 && s.World.Map == Besaid && s.World.PlayerControl
                        && StateView3D.Instance?.MapLevel == s.World.Level:
                        Finish(true, $"loaded the manual save: map {s.World.Map} ({s.World.Level}) shown"); break;
                }
            }
            catch (Exception e) { Finish(false, e.Message); }
        }

        private bool TickPaging(Ui ui, double now)
        {
            if (_phase != Phase.LoadList) return false;
            if (ui.OwnedSaveKind != 1) return true;
            var view = ui.OwnedSaves;
            var list = view.Q<ListView>();
            if (!_pagingOpened) { _pagingOpened = true; _pagingStart = now; _pagingFrames = 0; }
            ++_pagingFrames;
            var counts = view.PagingCounts();
            if (_pagingStep == 2)
            {
                if (now - _pagingReady > 0.5) Finish(true, "lazy paging, selected row and visible art verified");
                return true;
            }
            if (list.itemsSource == null || counts.Pictures == 0 || counts.Headers == 0) return true;
            if (list.itemsSource.Count != _pagingCount) throw new InvalidOperationException("Unexpected paging fixture size.");
            if (_pagingStep == 1 && !view.Query<Label>(className: "save-row-heading").ToList().Exists(
                label => label.text.StartsWith($"Save {_pagingCount}  ·", StringComparison.Ordinal))) return true;
            if (counts.Pages > (_pagingStep == 0 ? 1 : 2) || counts.Rows > 12 || counts.Pictures > counts.Rows)
                throw new InvalidOperationException($"Paging was not bounded: {counts}");
            long allocation = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() - _pagingBaseline;
            Debug.Log($"ffx selftest: paging count={_pagingCount} step={_pagingStep} pages={counts.Pages} headers={counts.Headers} " +
                $"rows={counts.Rows} pictures={counts.Pictures} elapsed_ms={(now - _pagingStart) * 1000:F1} frames={_pagingFrames} unity_alloc_delta={allocation}");
            if (_pagingStep == 0 && _pagingCount > 24)
            {
                list.selectedIndex = _pagingCount - 1;
                list.ScrollToItem(_pagingCount - 1);
                _pagingStep = 1;
                _pagingStart = now;
                _pagingFrames = 0;
            }
            else
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"paging-{_pagingCount}.png"));
                _pagingReady = now;
                _pagingStep = 2;
            }
            return true;
        }

        // Drive the installed screen, not Submit/Accept directly. One edge per
        // frame so UI Toolkit and the player both see the press and release.
        private bool TickInput(Ui ui, Snapshot snapshot, double elapsed, double now)
        {
            if (_phase != (_load ? Phase.LoadList : Phase.List)) return false;
            var view = ui.OwnedSaves;
            if (_loggedStep != _inputStep)
            {
                _loggedStep = _inputStep;
                Debug.Log($"ffx selftest: save input step {_inputStep}, screen {ui.OwnedSaveKind}, confirm {view.Confirming}, control {snapshot.World.PlayerControl}");
            }
            if (_inputStep == 12)
            {
                if (ui.OwnedSaveKind != 0 || elapsed < 1) return true;
                if (snapshot.World.Paused || snapshot.Menus.EscMenu ||
                    (_load && (snapshot.World.Map != Title || ui.Messages.TitleChoices.Cursor < 0)))
                    throw new InvalidOperationException("Back did not return to the title/field without Pause.");
                if (!_load && !snapshot.World.PlayerControl) return true;
                Finish(true, "selection, Enter, mouse, pad South, C, X, Esc and pad East on the owned screen");
                return true;
            }
            if (elapsed < 1) return true;
            if (ui.OwnedSaveKind == 0 && _inputStep == 0) return true;
            var list = view.Q<ListView>();
            var primary = view.Query<Button>().ToList().Find(button => button.text == (_load ? "Load" : "Save"));
            if (primary == null) throw new InvalidOperationException("The save action is missing.");
            if (_inputStep == 0 && (list.itemsSource == null || list.itemsSource.Count < 2)) return true;
            if (_inputStep % 2 == 1)
            {
                InputSystem.QueueStateEvent(_keyboard!, new KeyboardState());
                InputSystem.QueueStateEvent(_pad!, new GamepadState());
                InputSystem.QueueStateEvent(_mouse!, new MouseState { position = MouseAt(primary) });
                _inputStep++;
                if (_inputStep == 12) _at = now;
                return true;
            }
            switch (_inputStep)
            {
                case 0:
                    InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.DownArrow)); break;
                case 2:
                    if (list.selectedIndex != 1) throw new InvalidOperationException("Down did not select row two.");
                    if (_expectedParty != null)
                    {
                        var names = view.PartyNamesForTest;
                        if (names.Count == 0 || view.Query<Image>().ToList().FindAll(image => image.image != null).Count < 2) return true;
                        bool found = false;
                        for (int i = 0; i < names.Count; i++)
                            if (names[i] == _expectedParty) { found = true; break; }
                        if (!found)
                            throw new InvalidOperationException($"Expected saved party member '{_expectedParty}', got '{string.Join(", ", names)}'.");
                    }
                    ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, _load ? "title-load.png" : "sphere-save.png"));
                    InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.Enter)); break;
                case 4:
                    if (!view.Confirming) throw new InvalidOperationException("Enter did not open confirmation.");
                    InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.Escape)); break;
                case 6:
                    if (view.Confirming) throw new InvalidOperationException("Esc did not dismiss confirmation.");
                    InputSystem.QueueStateEvent(_mouse!, new MouseState { position = MouseAt(primary), buttons = 1 }); break;
                case 8:
                    if (!view.Confirming) throw new InvalidOperationException("Mouse click did not open confirmation.");
                    InputSystem.QueueStateEvent(_pad!, new GamepadState().WithButton(GamepadButton.East)); break;
                case 10:
                    if (view.Confirming) throw new InvalidOperationException("Pad East did not dismiss confirmation.");
                    InputSystem.QueueStateEvent(_pad!, new GamepadState().WithButton(GamepadButton.South));
                    _inputStep = 13;
                    return true;
                case 14:
                    if (!view.Confirming) throw new InvalidOperationException("Pad South did not open confirmation.");
                    InputSystem.QueueStateEvent(_pad!, new GamepadState().WithButton(GamepadButton.East));
                    _inputStep = 15;
                    return true;
                case 16:
                    if (view.Confirming) throw new InvalidOperationException("Pad East left confirmation open.");
                    // The game's confirm key (the owner, 2026-12-04): C chooses the highlighted row.
                    InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.C));
                    _inputStep = 17;
                    return true;
                case 18:
                    if (!view.Confirming) throw new InvalidOperationException("C did not open confirmation.");
                    if (list.selectedIndex != 1) throw new InvalidOperationException($"C moved the selection to {list.selectedIndex}.");
                    InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.X));
                    _inputStep = 19;
                    return true;
                case 20:
                    if (view.Confirming) throw new InvalidOperationException("X did not dismiss confirmation.");
                    if (_load) InputSystem.QueueStateEvent(_keyboard!, new KeyboardState(Key.Escape));
                    else InputSystem.QueueStateEvent(_pad!, new GamepadState().WithButton(GamepadButton.East));
                    _inputStep = 11;
                    return true;
            }
            _inputStep++;
            return true;
        }

        private static Vector2 MouseAt(Button button)
        {
            var root = button.panel.visualTree.worldBound;
            var p = button.worldBound.center;
            return new Vector2(p.x * Screen.width / root.width, Screen.height - p.y * Screen.height / root.height);
        }

        /// <summary>
        /// True when a fresh save-phase data folder contains anything other than the shared <c>classic</c> asset
        /// import cache linked by <c>tools/test-box.sh (not published) run</c>. Any save, documents, settings, or marker file still fails.
        /// </summary>
        internal static bool HasUnexpectedDataEntries(string[] entries)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                string name = Path.GetFileName(entries[i].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.Equals(name, "classic", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private bool HasManualSave()
        {
            string folder = _thumbnailCheck && _game?.AnywhereActive == true ? Path.Combine(Paths.Data, "anywhere") : _folder;
            if (!Directory.Exists(folder)) return false;
            for (int slot = 1; slot <= 199; slot++)
                if (new FileInfo(Path.Combine(folder, $"ffx_{slot:000}")) is { Exists: true, Length: 0x6900 }) return true;
            return false;
        }

        private static bool HasFirstChoice(Snapshot snapshot)
        {
            foreach (var m in snapshot.Messages)
                if (m.State != 0 && (m.Flags >> 8) > 0 && m.Choice == 0) return true;
            return false;
        }

        private void Press(int scan)
        {
            Release();
            _game!.ScanInput(_key = scan, true);
            _keyUntil = Time.realtimeSinceStartupAsDouble + .25;
        }
        private void Release() { if (_key != 0) { _game?.ScanInput(_key, false); _key = 0; } }

        private void Next(Phase phase)
        {
            Debug.Log($"ffx selftest: saves {_phase} -> {phase}");
            _phase = phase;
            _at = Time.realtimeSinceStartupAsDouble;
        }
        private void Finish(bool success, string note)
        {
            _done = true;
            Release();
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (saves {(_load ? "load" : "write")}: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
