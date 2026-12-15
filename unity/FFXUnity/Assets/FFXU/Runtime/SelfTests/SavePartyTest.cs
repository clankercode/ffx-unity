#nullable enable
using System;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// The party table of a save the game wrote itself (lane B420, save-party-all).
    ///
    /// <c>--selftest-save-party --devsave=N [--party-ui-scale=PCT] [--save-party-expect=N] [--save-party-classic]</c>,
    /// in the field of the developer save N (a fresh <c>--data-dir</c> under a <c>.scratch</c> folder): the quick save
    /// key writes a quick save. The check logs what the file's header holds at +5..+0xc (the game menu's player list
    /// when it was packed) beside the save body's front line and reserve, then Esc → Saves shows the table (Anywhere
    /// book), checked against <c>--save-party-expect</c> members, for its rule under the front line and for ending
    /// inside the details pane, and takes a picture. With <c>--save-party-classic</c> a byte-identical copy of the
    /// quick save is put in the Classic book (slot 1) and the Classic tab is pictured the same way. Developer saves
    /// only. The interface scale is set in memory. Pictures go to <c>selftest-shots/</c> in the data folder.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SavePartyTest : MonoBehaviour
    {
        private enum Phase { Field, Saving, Home, Page, Copy, ClassicTab, Classic }
        private const int Limit = 240;
        private Phase _phase;
        private bool _done, _scaled;
        private float _scale;
        private int _expect, _devsave;
        private string _tag = "", _classic = "";
        private bool _wantClassic;
        private double _started, _at, _controlSince;
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("SaveParty");

        private static double StepLimit(Phase phase) => phase switch
        {
            Phase.Field => 150,     // the boot and the developer save's map load
            Phase.Saving => 10,     // the write on a worker
            _ => 6,
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-save-party") || GameSettings.Arg("selftest-save-party") != null)
                new GameObject("Save party check").AddComponent<SavePartyTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            if (InterfaceScale.Parse(GameSettings.Arg("party-ui-scale")) is { } scale) _scale = scale;
            _expect = GameSettings.Int("save-party-expect", 0);
            _wantClassic = GameSettings.Flag("save-party-classic");
            _devsave = GameSettings.Int("devsave", 0);
            _tag = $"devsave{_devsave}-{Math.Round(_scale * 100).ToString(CultureInfo.InvariantCulture)}";
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            // Never automate the owner's save folder, including an existing Unity data directory.
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit fresh --data-dir under .scratch is required"); return; }
            bool scratch = false;
            for (var directory = new DirectoryInfo(Paths.Data); directory != null; directory = directory.Parent)
            {
                if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) { Finish(false, "test data must not be symlinked"); return; }
                if (directory.Name == ".scratch" && directory.FullName != Paths.Data) scratch = true;
            }
            if (!scratch) Finish(false, "test data must be under .scratch");
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (_host == null)
            {
                _host = host;
                host.Capture(this, true);   // the check owns the input
                game.SetFocus(true);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            if (host.View.Current is not { } s) return;
            var page = ui.OwnedSaves;
            string State() => $"map {s.World.Map:x}, control {s.World.PlayerControl}, battle {s.World.Battle}, loading {s.World.MapLoading}, "
                + $"save {game.SaveAvailability}, busy {ui.SaveBusy}, menu {ui.Pause.Screen}, notice '{ui.SaveNotice}', "
                + $"page listed {page.Listed} classic {page.ClassicBook} selected {page.Selected?.Label}, status '{page.Status}'";
            if (now - _started > Limit) { Finish(false, $"timed out in {_phase}: {State()}"); return; }
            if (_stall.CheckElapsed(now - _at, (int)_phase, StepLimit(_phase), () => $"the save-party {_phase} step to finish ({State()})"))
            {
                Finish(false, _stall.Message);
                return;
            }
            double elapsed = now - _at;
            bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!field) _controlSince = 0; else if (_controlSince == 0) _controlSince = now;
            switch (_phase)
            {
                case Phase.Field when field && now - _controlSince > 3 && game.SaveAvailability == 1 && ui.Pause.Warm:
                    if (!_scaled && _scale > 0f)
                    {
                        _scaled = true;
                        UserSettings.Current.UiScale = _scale;   // in memory: a pure run
                        ui.SetScale(_scale);
                    }
                    ui.QuickSaveKey(game);
                    if (!ui.SaveBusy) { Finish(false, $"the quick save key did not save in the field: {ui.SaveNotice}"); return; }
                    Next(Phase.Saving, now);
                    break;
                case Phase.Saving when !ui.SaveBusy && elapsed > 1:
                    if (!LogSavedFile(ui)) return;
                    ui.Pause.Open(host, game, false);
                    Next(Phase.Home, now);
                    break;
                case Phase.Home when ui.Pause.Blocking && elapsed > .5:
                    Keys(ui, down: true);
                    if (ui.Pause.Cursor != (int)PauseView.HomeRow.Saves) { Finish(false, $"Down from Resume is row {ui.Pause.Cursor}, not Saves"); return; }
                    Keys(ui, confirm: true);
                    if (ui.Pause.Screen != "Saves" || !ui.SavesPageOpen) { Finish(false, $"the Saves row opened '{ui.Pause.Screen}'"); return; }
                    Next(Phase.Page, now);
                    break;
                case Phase.Page when page.Listed && elapsed > .7:
                    if (page.Selected == null) { page.SelectForTest(false, false, ""); break; }   // the newest quick save
                    if (page.PartyNamesForTest.Count == 0) break;
                    if (!ShowTable(page, "Anywhere tab")) return;
                    if (!_wantClassic) { Finish(true, Summary(page)); return; }
                    Next(Phase.Copy, now);
                    break;
                case Phase.Copy when elapsed > .3:
                    // the same bytes as the Classic book's slot 1: its tab shows the table of a save made at a sphere
                    if (page.Selected is not { } quick || ui.SaveLibrary.Load(quick) is not { Length: SaveLibrary.SaveSize } bytes)
                    { Finish(false, "the quick save could not be read back"); return; }
                    Directory.CreateDirectory(_classic);
                    File.WriteAllBytes(Path.Combine(_classic, "ffx_001"), bytes);
                    Debug.Log("ffx selftest: ok   the quick save is copied byte for byte into the Classic book as save 1");
                    Next(Phase.ClassicTab, now);
                    break;
                case Phase.ClassicTab when elapsed > .3:
                    if (!page.SelectForTest(true, true, "1")) break;   // the Classic book and its slot 1, once listed
                    Next(Phase.Classic, now);
                    break;
                case Phase.Classic when page.Listed && page.ClassicBook && page.Selected is { Stock: true, Classic: true }
                    && page.PartyNamesForTest.Count > 0 && elapsed > .7:
                    if (!ShowTable(page, "Classic tab")) return;
                    Finish(true, Summary(page));
                    break;
            }
        }

        /// <summary>What the file the game wrote holds: the header's party bytes beside the save body's party lists.</summary>
        private bool LogSavedFile(Ui ui)
        {
            var entries = ui.SaveLibrary.ReadManagedEntries();
            if (entries.Count != 1 || ui.SaveLibrary.Load(entries[0]) is not { Length: SaveLibrary.SaveSize } bytes)
            { Finish(false, $"{entries.Count} quick save(s) after the key, or the first could not be read back"); return false; }
            var party = ui.SaveLibrary.ReadParty(entries[0]);
            static string Ids(byte[] file, int at, int count)
            {
                var ids = "";
                for (int i = 0; i < count; i++)
                    if (file[at + i] < 18) ids += (ids.Length == 0 ? "" : " ") + file[at + i];
                return ids.Length == 0 ? "-" : ids;
            }
            int front = 0;
            foreach (var member in party) if (member.FrontLine) front++;
            Debug.Log($"ffx selftest: save-party: {entries[0].ShortName} '{entries[0].Label}' ({bytes.Length} bytes): header +5..+0xc holds "
                + $"[{Ids(bytes, 5, 7)}] (the game menu's player list when it was packed, 0xff padded); the save body has the front line "
                + $"[{Ids(bytes, SaveLibrary.FrontLineOffset, 3)}] and the reserve [{Ids(bytes, SaveLibrary.ReserveOffset, 17)}]; "
                + $"the table lists {party.Count} ({front} in the front line; * is any other): {string.Join(", ", PartyNames(party))}");
            return true;
        }

        private static string[] PartyNames(System.Collections.Generic.List<SavedPartyMember> party)
        {
            var names = new string[party.Count];
            for (int i = 0; i < party.Count; i++) names[i] = Names[party[i].Id] + (party[i].FrontLine ? "" : "*");
            return names;
        }

        private static readonly string[] Names =
        {
            "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour", "Valefor", "Ifrit", "Ixion", "Shiva", "Bahamut", "Anima", "Yojimbo",
            "Cindy", "Sandy", "Mindy",
        };

        /// <summary>The table as it lies on screen; false when it is not what the lane promised.</summary>
        private bool ShowTable(AnywhereLoadView page, string tab)
        {
            var names = page.PartyNamesForTest;
            int front = page.PartyFrontLineForTest;
            var table = page.Q<VisualElement>("save-party-table");
            var details = page.Q<ScrollView>(className: "save-details");
            var picture = page.Q<VisualElement>("save-picture-frame");
            var divider = page.Q<VisualElement>(className: "save-party-divider");
            float paneBottom = details.contentViewport.worldBound.yMax, paneHeight = details.contentViewport.layout.height;
            bool dividerShown = divider.resolvedStyle.display != DisplayStyle.None;
            bool fits = table.worldBound.yMax <= paneBottom + 0.5f;
            string N(float value) => value.ToString("F0", CultureInfo.InvariantCulture);
            Debug.Log($"ffx selftest: save-party: {_tag} {tab}: {page.Selected?.Label}  ·  {Screen.width}x{Screen.height}, UI scale "
                + $"{InterfaceScale.Percent(UserSettings.Current.UiScale)} (panel {InterfaceScale.Panel(UserSettings.Current.UiScale).ToString("0.00", CultureInfo.InvariantCulture)}): "
                + $"{names.Count} rows [{string.Join(", ", names)}], {front} of them the front line, the rule under the front line "
                + $"{(dividerShown ? $"{N(divider.worldBound.height)} px tall" : "not shown")}; picture {N(picture.layout.width)}x{N(picture.layout.height)}, "
                + $"table {N(table.layout.height)} px tall, its bottom edge {N(table.worldBound.yMax)} against the details pane's {N(paneBottom)} "
                + $"(pane {N(paneHeight)} px): {(fits ? "the whole table is in view" : "IT DOES NOT FIT")}; panel {N(page.PanelBounds.width)}x{N(page.PanelBounds.height)}");
            if (_expect > 0 && names.Count != _expect)
            { Finish(false, $"{tab}: the table lists {names.Count} members, expected {_expect}: {string.Join(", ", names)}"); return false; }
            if (!fits) { Finish(false, $"{tab}: the table's bottom edge {N(table.worldBound.yMax)} is below the details pane's {N(paneBottom)}"); return false; }
            if (dividerShown != (front > 0 && front < names.Count))
            { Finish(false, $"{tab}: the rule between the front line and the rest is {(dividerShown ? "shown" : "not shown")} for {front} of {names.Count}"); return false; }
            Shot($"save-party-{_tag}-{tab.Split(' ')[0].ToLowerInvariant()}");
            return true;
        }

        private static void Keys(Ui ui, bool up = false, bool down = false, bool left = false, bool right = false, bool confirm = false, bool back = false) =>
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = up, Down = down, Left = left, Right = right, Confirm = confirm, Back = back, Escape = back, AnyKey = true });

        private static void Shot(string name)
        {
            string directory = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: picture {file}");
        }

        private string Summary(AnywhereLoadView page) =>
            $"developer save {_devsave}, {Screen.width}x{Screen.height}, UI scale {InterfaceScale.Percent(UserSettings.Current.UiScale)}: "
            + $"{page.Selected?.Label} lists {page.PartyNamesForTest.Count} [{string.Join(", ", page.PartyNamesForTest)}], the whole table in view";

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: save party: {_phase} -> {phase}");
            _phase = phase;
            _at = now;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (save party: {note})");
            StartCoroutine(Exit(success));
        }

        // one more frame, so a picture asked for this frame is written
        private static System.Collections.IEnumerator Exit(bool success)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
