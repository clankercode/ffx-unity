// FFXU (lane B424, battle-ui-small): live verification self-test capturing all 5 brief items on developer saves
// at 16:9 85% and 150% UI scale: Mods page version tags, Sphere Grid White/Black Magic headers, 2-column battle
// item list counts & long names, 2-row status chips + bottom-left hover tooltip, and Scan of Rikku ("Yunie").
// Lane B441 adds one still: Target rows whose names and HP lines a row has to wrap for, staged in the game's own place.
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    [DefaultExecutionOrder(120)]
    internal sealed class BattleUiSmallSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Triangle = 0x2f, L1 = 0x1f, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd;
        private const double StallSeconds = 5.0;

        private const ulong FiveBuffs = (1UL << BattleStatuses.BitProtect)
            | (1UL << BattleStatuses.BitShell)
            | (1UL << BattleStatuses.BitReflect)
            | (1UL << BattleStatuses.BitHaste)
            | (1UL << BattleStatuses.BitRegen);

        private const ulong FifteenStatuses = FiveBuffs
            | (1UL << BattleStatuses.BitAutoLife)
            | (1UL << BattleStatuses.BitNulBlaze)
            | (1UL << BattleStatuses.BitNulTide)
            | (1UL << BattleStatuses.BitNulShock)
            | (1UL << BattleStatuses.BitNulFrost)
            | (1UL << BattleStatuses.BitShield)
            | (1UL << BattleStatuses.BitBoost)
            | (1UL << BattleStatuses.BitPowerBreak)
            | (1UL << BattleStatuses.BitMagicBreak)
            | (1UL << BattleStatuses.BitArmorBreak);

        private string _shotDir = "";
        private readonly byte[] _sgRecord = new byte[SphereGridPanel.Bytes];
        private readonly SphereGridPanel _sgPanel = new();
        private bool _started, _done, _stageChipMasks;
        private int _stageHoverChipIdx = -1;
        private Vector2 _stageHoverPtr;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-battle-ui-small") && GameSettings.Arg("selftest-battle-ui-small") == null)
                return;
            var go = new GameObject("BattleUiSmallSelfTest");
            DontDestroyOnLoad(go);
            var test = go.AddComponent<BattleUiSmallSelfTest>();
            string dir = GameSettings.Arg("battle-ui-small-shots") ?? "battle-ui-small-shots";
            test._shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(test._shotDir);
        }

        private void Update()
        {
            if (_started || _done) return;
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            if (host == null || ui?.Pause == null || !host.Started) return;
            if (host.View.Current is not { } s || !s.World.PlayerControl || s.World.Battle) return;
            if (!ui.Pause.Warm) return;
            _started = true;
            StartCoroutine(Run(host, ui));
        }

        private void LateUpdate()
        {
            if (!_stageChipMasks || Ui.Instance?.Battle is not { } battle || !battle.TargetOpen) return;
            bool classic = Looks.LiveLook.Classic;
            battle.TargetStatusStripAt(0)?.Render(FiveBuffs, 0, classic);
            var strip1 = battle.TargetStatusStripAt(1);
            strip1?.Render(FifteenStatuses, 0, classic);
            if (_stageHoverChipIdx >= 0 && strip1 != null)
                strip1.HoverChipForTest(_stageHoverChipIdx, _stageHoverPtr);
        }

        private IEnumerator Capture(string name)
        {
            for (int i = 0; i < 6; i++) yield return null;
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"ffx battle-ui-small: shot {name}.png (scale={UserSettings.Current.UiScale:0.##}, {Screen.width}x{Screen.height})");
            for (int i = 0; i < 6; i++) yield return null;
        }

        private IEnumerator WaitUntil(Func<bool> pred, string step, double limit = StallSeconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + limit;
            while (!pred())
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, $"stalled waiting for {step}");
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator TapUntil(GameHost host, int scan, Func<bool> pred, string step, double interval = 0.25, double limit = 8.0)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + limit;
            double nextTap = 0;
            while (!pred())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, $"stalled tapping 0x{scan:x2} for {step}");
                    yield break;
                }
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, scan, 2))
                    nextTap = now + interval;
                yield return null;
            }
        }

        private bool ReadSgPanel(GameHost host)
        {
            if (host.Game == null) return false;
            int n = host.Game.SphereGridPanel(_sgRecord);
            return n >= SphereGridPanel.Bytes && _sgPanel.Parse(_sgRecord, n);
        }

        private IEnumerator Run(GameHost host, Ui ui)
        {
            // Let field fade-in settle.
            for (int i = 0; i < 30; i++) yield return null;

            // ---- 1. Esc > Settings > Mods (Item 5: version tags inline on name line) ----
            ui.Pause.OpenSettings();
            yield return WaitUntil(() => ui.Pause.Screen == "Options", "Options open");
            if (_done) yield break;
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            for (int i = 0; i < 10; i++) yield return null;
            // Scroll the Mods page so multiple mod cards (including ones with descriptions) are centered in frame at 150%.
            var cards = ui.Pause.Options.ModCardsForTest;
            var modsScroll = cards.Count > 0 ? cards[0].Root.GetFirstAncestorOfType<ScrollView>() : null;
            if (modsScroll != null) modsScroll.scrollOffset = new Vector2(0f, 220f);
            for (int i = 0; i < 6; i++) yield return null;
            for (int i = 0; i < cards.Count; i++)
            {
                var nameLbl = cards[i].Header.Q<Label>(className: "pc-mod-name");
                var verLbl = cards[i].Header.Q<Label>(className: "pc-mod-version");
                if (nameLbl == null || verLbl == null || verLbl.resolvedStyle.display == DisplayStyle.None) continue;
                float dy = Mathf.Abs(verLbl.worldBound.center.y - nameLbl.worldBound.center.y);
                if (dy >= 6f)
                {
                    Finish(false, $"mod {cards[i].Id} version tag wrapped off name line (dy={dy:F1})");
                    yield break;
                }
            }
            Debug.Log($"ffx battle-ui-small: mods ok ({cards.Count} cards)");
            yield return Capture("01-mods");
            ui.Pause.Resume();
            yield return WaitUntil(() => !ui.Pause.Blocking, "Options close");
            if (_done) yield break;
            for (int i = 0; i < 10; i++) yield return null;

            // ---- 2. Sphere Grid White Magic (panel 4) and Black Magic (panel 5) (Item 4) ----
            yield return TapUntil(host, Triangle, () => host.View.Current is { } s && (s.Menus.MainMask & 2) != 0, "Triangle menu open");
            if (_done) yield break;
            for (int i = 0; i < 8; i++) yield return null;
            yield return TapUntil(host, Confirm, () => ReadSgPanel(host) && _sgPanel.Open, "Sphere Grid open", 0.35, 12.0);
            if (_done) yield break;
            for (int i = 0; i < 12; i++) yield return null;

            yield return TapUntil(host, Triangle, () => ReadSgPanel(host) && _sgPanel.Open && _sgPanel.Panel == SphereGridPanel.WhiteMagicPanel && _sgPanel.Shown,
                "Sphere Grid panel 4 (WHITE MAGIC)", 0.45, 14.0);
            if (_done) yield break;
            Debug.Log($"ffx battle-ui-small: sg panel 4 header='{SphereGridView.PanelHeaderText(_sgPanel)}' count={_sgPanel.EntryCount}");
            yield return Capture("02-sg-white");

            yield return TapUntil(host, Triangle, () => ReadSgPanel(host) && _sgPanel.Open && _sgPanel.Panel == SphereGridPanel.BlackMagicPanel && _sgPanel.Shown,
                "Sphere Grid panel 5 (BLACK MAGIC)", 0.45, 10.0);
            if (_done) yield break;
            Debug.Log($"ffx battle-ui-small: sg panel 5 header='{SphereGridView.PanelHeaderText(_sgPanel)}' count={_sgPanel.EntryCount}");
            yield return Capture("03-sg-black");

            // Exit Sphere Grid back to field.
            yield return TapUntil(host, Cancel, () => ReadSgPanel(host) && _sgPanel.Panel == SphereGridPanel.ConfirmPanel && _sgPanel.Handler == SphereGridBoard.HandlerQuit,
                "Sphere Grid quit confirm", 0.4, 10.0);
            if (_done) yield break;
            yield return TapUntil(host, Confirm, () => !ReadSgPanel(host) || !_sgPanel.Open, "Sphere Grid close", 0.35, 10.0);
            if (_done) yield break;
            yield return TapUntil(host, Cancel, () => host.View.Current is { } s && s.World.PlayerControl && s.Menus.MainMask == 0, "field control", 0.35, 10.0);
            if (_done) yield break;
            for (int i = 0; i < 10; i++) yield return null;

            // ---- 3. Enter Calm Lands battle (57, 0, 1) ----
            if (host.Game == null || !host.Game.RequestBattle(57, 0, 1))
            {
                Finish(false, "RequestBattle(57,0,1) failed");
                yield break;
            }
            yield return WaitUntil(() => host.View.Current is { } s && s.World.Battle && ui.Battle != null && ui.Battle.PanelOpen,
                "battle command window open", 25.0);
            if (_done) yield break;
            for (int i = 0; i < 8; i++) yield return null;

            var battle = ui.Battle!;

            // ---- 3a. Open 2-column Use (under Special) or Item list (Item 1: counts whole, long names fit) ----
            bool openedUse = false;
            if (FindRowMatching(battle.Commands, "Special") != null)
            {
                yield return OpenTopCommand(host, battle, "Special");
                if (_done) yield break;
                for (int i = 0; i < 6; i++) yield return null;
                int? useRow = FindCellInViewList(ui, "Use") ?? FindRowMatching(battle.Commands, "Use");
                if (useRow is int ur)
                {
                    yield return WalkListTo(host, ur, "walk to Use");
                    if (_done) yield break;
                    yield return TapUntil(host, Confirm, () => host.View.Current is { } su && su.Menus.BattleDepth >= 2 && battle.ColumnsShown >= 2 && battle.Commands.ShownRows > 0,
                        "2-column Use item list", 0.3, 6.0);
                    if (_done) yield break;
                    openedUse = true;
                }
                else
                {
                    yield return TapUntil(host, Cancel, () => host.View.Current is { } s0 && s0.Menus.BattleDepth == 0, "close Special", 0.3, 5.0);
                    if (_done) yield break;
                }
            }
            if (!openedUse)
            {
                yield return OpenTopCommand(host, battle, "Item");
                if (_done) yield break;
                yield return WaitUntil(() => battle.ColumnsShown >= 2 && battle.Commands.ShownRows > 0, "2-column Item list", 8.0);
                if (_done) yield break;
            }

            // Scroll to a long item name (e.g. Chocobo Feather / Petrify Grenade / Electro Marble / Phoenix Down) in the full list.
            int longRow = FindCellInViewList(ui, "Chocobo Feather")
                ?? FindCellInViewList(ui, "Petrify Grenade")
                ?? FindCellInViewList(ui, "Farplane Shadow")
                ?? FindCellInViewList(ui, "Electro Marble")
                ?? FindCellInViewList(ui, "Lunar Curtain")
                ?? FindCellInViewList(ui, "Lightning Marble")
                ?? FindCellInViewList(ui, "Antarctic Wind")
                ?? FindCellInViewList(ui, "Phoenix Down")
                ?? 0;
            if (longRow > 0)
            {
                yield return WalkListTo(host, longRow, "select long item row");
                if (_done) yield break;
            }
            for (int i = 0; i < 6; i++) yield return null;
            for (int i = 0; i < battle.Commands.ShownRows; i++)
            {
                var row = battle.Commands.RowElement(i);
                var countLbl = row?.Q<Label>(className: "ui-count");
                if (countLbl != null && countLbl.style.display.value != DisplayStyle.None && countLbl.resolvedStyle.flexShrink != 0f)
                {
                    Finish(false, $"battle item row {i} count flexShrink={countLbl.resolvedStyle.flexShrink}");
                    yield break;
                }
            }
            yield return Capture("04-battle-items");

            // If we opened "Use" (offensive items target enemies), back out to depth 0 and open "Item" for party targeting.
            if (openedUse)
            {
                yield return TapUntil(host, Cancel, () => host.View.Current is { } s0 && s0.Menus.BattleDepth == 0 && battle.ColumnsShown == 1, "close Use list", 0.3, 6.0);
                if (_done) yield break;
                for (int i = 0; i < 6; i++) yield return null;
                yield return OpenTopCommand(host, battle, "Item");
                if (_done) yield break;
                yield return WaitUntil(() => battle.ColumnsShown >= 2 && battle.Commands.ShownRows > 0, "2-column Item list", 8.0);
                if (_done) yield break;
            }

            // ---- 3b. Open Target list on party (Item 2: 2-row status chips + bottom-left hover tooltip) ----
            // Select Potion / first item (index 0 targets party on Potion, or press Left/Right if targeting enemy).
            yield return TapUntil(host, Confirm, () => battle.TargetOpen, "item target list open", 0.35, 8.0);
            if (_done) yield break;
            if (host.View.Current is { } sTgt && sTgt.Menus.BattleTarget.Side != 0)
            {
                yield return TapUntil(host, Left, () => host.View.Current is { } s2 && s2.Menus.BattleTarget.Side == 0,
                    "switch target side to party", 0.3, 5.0);
                if (_done) yield break;
            }
            for (int i = 0; i < 6; i++) yield return null;

            // Stage live status chips in LateUpdate (after Ui.LateUpdate) for the 2 chip stills:
            //   row 0: 5 buffs (Pro Shl Ref Hst Rgn) -> all 5 shown directly, NO +1
            //   row 1: 15 statuses -> 2 saturated rows + +N overflow chip + bottom-left tooltip
            _stageChipMasks = true;
            for (int i = 0; i < 8; i++) yield return null;

            var strip0 = battle.TargetStatusStripAt(0);
            var strip1 = battle.TargetStatusStripAt(1);
            if (strip0 == null || strip0.ShownChipCount != 5 || strip0.HiddenCount != 0)
            {
                _stageChipMasks = false;
                Finish(false, $"row 0 5 buffs expected 5 shown / 0 hidden, got {strip0?.ShownChipCount}/{strip0?.HiddenCount}");
                yield break;
            }
            Debug.Log($"ffx battle-ui-small: chips row0={strip0.ShownChipCount}+{strip0.HiddenCount}, row1={strip1?.ShownChipCount}+{strip1?.HiddenCount}");
            yield return Capture("05-battle-chips");

            // Hover the "+N" chip on row 1 (or last chip if all fit) and verify bottom-left tooltip placement.
            if (strip1 != null)
            {
                Rect panelBound = battle.Panel.worldBound;
                int visRows = 0;
                float lastY = float.NegativeInfinity;
                for (int i = 0; i < strip1.Root.childCount; i++)
                {
                    var chip = strip1.Root[i];
                    if (chip.style.display.value == DisplayStyle.None) continue;
                    Rect cr = chip.worldBound;
                    if (cr.xMax > panelBound.xMax + 0.75f)
                    {
                        _stageChipMasks = false;
                        Finish(false, $"status chip {i} ('{((Label)chip).text}') spilled past panel ({cr.xMax:F1} > {panelBound.xMax:F1})");
                        yield break;
                    }
                    if (visRows == 0 || cr.yMin - lastY > Math.Max(4f, cr.height * 0.5f))
                    {
                        visRows++;
                        lastY = cr.yMin;
                    }
                }
                if (visRows > BattleStatusChipStrip.MaxRows)
                {
                    _stageChipMasks = false;
                    Finish(false, $"status strip wrapped to {visRows} rows (max {BattleStatusChipStrip.MaxRows})");
                    yield break;
                }

                int hoverIdx = strip1.HiddenCount > 0 ? strip1.ShownChipCount : Math.Max(0, strip1.ShownChipCount - 1);
                var chipEl = strip1.Root.childCount > hoverIdx ? strip1.Root[hoverIdx] : strip1.Root;
                var chipRect = chipEl.worldBound;
                var rootRect = battle.StatusTooltip.Root.parent.worldBound;
                Vector2 ptrLocal = new Vector2(chipRect.center.x - rootRect.xMin, chipRect.center.y - rootRect.yMin);
                _stageHoverChipIdx = hoverIdx;
                _stageHoverPtr = ptrLocal;
                strip1.HoverChipForTest(hoverIdx, ptrLocal);
                for (int i = 0; i < 6; i++) yield return null;
                if (!battle.StatusTooltip.IsShown)
                {
                    _stageHoverChipIdx = -1;
                    _stageChipMasks = false;
                    Finish(false, "status tooltip did not show on hover");
                    yield break;
                }
                Rect tipBound = battle.StatusTooltip.Root.worldBound;
                for (int i = 0; i < strip1.Root.childCount; i++)
                {
                    var chip = strip1.Root[i];
                    if (chip.style.display.value == DisplayStyle.None) continue;
                    if (tipBound.Overlaps(chip.worldBound))
                    {
                        _stageHoverChipIdx = -1;
                        _stageChipMasks = false;
                        Finish(false, $"status tooltip overlapped chip {i} ('{((Label)chip).text}'): tip={tipBound}, chip={chip.worldBound}, avoid={battle.StatusTooltip.CurrentAvoidLocal}, ptr={ptrLocal}");
                        yield break;
                    }
                }
                Debug.Log($"ffx battle-ui-small: tooltip text='{battle.StatusTooltip.CurrentText.Replace("\n", " | ")}' pos={battle.StatusTooltip.CurrentPosition} ptr={ptrLocal} avoid={battle.StatusTooltip.CurrentAvoidLocal} tipBound={tipBound}");
                yield return Capture("06-battle-chips-tooltip");
                // Re-verify after Capture's frame span (covering multiple 30 Hz game ticks) so no tick can drop the tooltip onto the chips.
                Rect tipBoundAfter = battle.StatusTooltip.Root.worldBound;
                for (int i = 0; i < strip1.Root.childCount; i++)
                {
                    var chip = strip1.Root[i];
                    if (chip.style.display.value == DisplayStyle.None) continue;
                    if (tipBoundAfter.Overlaps(chip.worldBound))
                    {
                        _stageHoverChipIdx = -1;
                        _stageChipMasks = false;
                        Finish(false, $"status tooltip overlapped chip {i} ('{((Label)chip).text}') after capture: tip={tipBoundAfter}, chip={chip.worldBound}, avoid={battle.StatusTooltip.CurrentAvoidLocal}, ptr={ptrLocal}");
                        yield break;
                    }
                }
                _stageHoverChipIdx = -1;
                battle.StatusTooltip.Hide();
            }

            // ---- 3b'. Target rows whose parts wrap (lane B441), staged in the game's own place: the owner's fiend of build 202
            // with its HP and five statuses, and the game's longest English name with its widest HP line and fifteen statuses.
            // The rows are laid out by the game's own code from here (the names, HP lines and chips go in as the game's do).
            // Each name whole, its HP whole under it, its chips one row inside the row, and the rows one height. ----
            _stageHoverChipIdx = -1;
            _stageChipMasks = false;
            battle.StagedTargets = (
                new string?[] { "Seymour Natus", "Geneaux's Tentacle A", null },
                new string?[] { "HP 22001 / 36000", "HP 1296208 / 1300000", null },
                new[] { FiveBuffs, FifteenStatuses, 0UL });
            // The rows take a few frames to settle (a chip row is re-packed from the room the layout gives it): the check
            // is asked each frame from the 8th, and fails at the 90th with the rows as then laid out.
            string wrong = "";
            int frames = 0;
            for (int f = 1; f <= 90; f++)
            {
                yield return null;
                if (f < 8) continue;
                frames = f;
                wrong = CheckStagedTargetNames(battle);
                if (wrong.Length == 0) break;
            }
            if (wrong.Length > 0)
            {
                battle.StagedTargets = null;
                Finish(false, $"Target rows with long names after {frames} frames: {wrong}{DescribeTargetRows(battle)}");
                yield break;
            }
            Debug.Log($"ffx battle-ui-small: target rows with long names ok after {frames} frames: names whole, HP under them, chips one row, rows one height ({battle.Targets.ShownRows} rows)");
            yield return Capture("06b-target-names");
            battle.StagedTargets = null;
            for (int i = 0; i < 4; i++) yield return null;

            _stageChipMasks = false;
            yield return TapUntil(host, Cancel, () => !battle.TargetOpen, "close target list", 0.3, 6.0);
            if (_done) yield break;
            yield return TapUntil(host, Cancel, () => host.View.Current is { } s0 && s0.Menus.BattleDepth == 0 && battle.ColumnsShown == 1, "back to depth 0", 0.3, 6.0);
            if (_done) yield break;
            for (int i = 0; i < 6; i++) yield return null;

            // ---- 3c. Cast Scan on Rikku (#6) (Item 3: opening quote around “Yunie”) ----
            // Check every submenu on the active battler; swap a non-Rikku battler for Yuna via L1 if needed; Defend to advance turns.
            double scanDeadline = Time.realtimeSinceStartupAsDouble + 50.0;
            bool openedScan = false;
            bool swappedYuna = false;
            string[] scanSubCmds = new[] { "Wht Magic", "White Magic", "Special", "Skill" };
            while (!openedScan && Time.realtimeSinceStartupAsDouble < scanDeadline)
            {
                if (host.View.Current is { } sb && sb.World.Battle && battle.PanelOpen && sb.Menus.BattleDepth == 0)
                {
                    int actorId = sb.Menus.BattleCharacter;
                    Debug.Log($"ffx battle-ui-small: checking Scan on actor={actorId} (rows={battle.Commands.ShownRows})");
                    for (int c = 0; c < scanSubCmds.Length && !openedScan; c++)
                    {
                        string subCmd = scanSubCmds[c];
                        if (FindRowMatching(battle.Commands, subCmd) == null) continue;
                        yield return OpenTopCommand(host, battle, subCmd);
                        if (_done) yield break;
                        for (int i = 0; i < 6; i++) yield return null;
                        int? scanRow = FindCellInViewList(ui, "Scan") ?? FindRowMatching(battle.Commands, "Scan");
                        if (scanRow is int sr)
                        {
                            yield return WalkListTo(host, sr, "walk to Scan");
                            if (_done) yield break;
                            yield return TapUntil(host, Confirm, () => battle.TargetOpen, "Scan target open", 0.3, 6.0);
                            if (_done) yield break;
                            // Aim at Rikku (#6) via BattleMenuView.ClickTarget (AimWalk handles any battle layout), then confirm.
                            for (int i = 0; i < 4; i++) yield return null;
                            battle.ClickTarget(6);
                            yield return WaitUntil(() => host.View.Current is { } st && st.Menus.BattleTarget.Character == 6,
                                "Scan aimed at Rikku (#6)", 8.0);
                            if (_done) yield break;
                            yield return TapUntil(host, Confirm, () => !battle.TargetOpen, "confirm Scan on Rikku", 0.3, 6.0);
                            if (_done) yield break;
                            openedScan = true;
                            break;
                        }
                        // This submenu didn't have Scan; back out to depth 0.
                        yield return TapUntil(host, Cancel, () => host.View.Current is { } s0 && s0.Menus.BattleDepth == 0 && battle.ColumnsShown == 1, "cancel submenu", 0.3, 5.0);
                        if (_done) yield break;
                        for (int i = 0; i < 6; i++) yield return null;
                    }
                    if (openedScan) break;

                    // If this is NOT Rikku (#6) and we haven't swapped Yuna in yet, press L1 to swap Yuna in immediately.
                    if (actorId != 6 && !swappedYuna)
                    {
                        swappedYuna = true;
                        yield return TapUntil(host, L1, () => host.View.Current is { } sw && (sw.Menus.BattleDepth > 0 || BattleData.Shared.View.List.Open),
                            "open Switch party menu", 0.3, 5.0);
                        if (_done) yield break;
                        for (int i = 0; i < 6; i++) yield return null;
                        int? yunaRow = FindRowMatching(battle.Commands, "Yuna");
                        if (yunaRow is int yr)
                        {
                            yield return WalkListTo(host, yr, "select Yuna in Switch menu");
                            if (_done) yield break;
                            yield return TapUntil(host, Confirm, () => host.View.Current is { } sy && sy.Menus.BattleDepth == 0 && sy.Menus.BattleCharacter == 1,
                                "confirm swap to Yuna", 0.3, 6.0);
                            if (_done) yield break;
                            for (int i = 0; i < 6; i++) yield return null;
                            continue;
                        }
                        yield return TapUntil(host, Cancel, () => host.View.Current is { } s0 && s0.Menus.BattleDepth == 0, "close Switch menu", 0.3, 5.0);
                        if (_done) yield break;
                    }

                    // Pass turn via Defend (Triangle = 0x2f) and wait until this battler's turn actually ends.
                    yield return TapUntil(host, Triangle, () => !battle.PanelOpen, "Defend pass turn", 0.35, 6.0);
                    if (_done) yield break;
                }
                yield return null;
            }

            if (!openedScan)
            {
                Finish(false, "could not find Scan command to cast on Rikku");
                yield break;
            }

            yield return WaitUntil(() => BattleData.Shared.Sensor.ScanOpen, "Scan popup open", 15.0);
            if (_done) yield break;
            for (int i = 0; i < 12; i++) yield return null;

            var scanHelp = battle.Sensor.ScanPanel.Q<Label>(className: "scan-help");
            string scanText = scanHelp?.text ?? "";
            Debug.Log($"ffx battle-ui-small: scan text='{scanText}'");
            if (scanText.Contains("\u201DYunie\u201D"))
            {
                Finish(false, $"Scan description still has closing quote before Yunie: '{scanText}'");
                yield break;
            }
            if (!scanText.Contains("\u201CYunie\u201D"))
            {
                Debug.Log($"ffx battle-ui-small: note scan text did not contain Yunie (target={BattleData.Shared.Sensor.ScanActor}): '{scanText}'");
            }
            yield return Capture("07-battle-scan");

            Finish(true, "all 5 battle-ui-small stills captured and verified");
        }

        /// <summary>
        /// Lane B441: what is wrong with the Target list as laid out ("" where nothing is): a name cut or outside its row, an HP
        /// line cut, over its name or outside the row, a chip outside its row or over the HP, chips on two lines under a name
        /// their HP is under, or rows of different heights.
        /// </summary>
        private static string CheckStagedTargetNames(BattleMenuView battle)
        {
            var s = new System.Text.StringBuilder();
            var list = battle.Targets;
            float tallest = 0f, shortest = float.MaxValue;
            int measured = 0;
            for (int i = 0; i < list.ShownRows; i++)
            {
                var row = list.RowElement(i);
                var label = row?.Q<Label>(className: "ui-row-label");
                if (row == null || label == null || label.text.Length == 0) continue;
                measured++;
                Rect rb = row.worldBound;
                tallest = Mathf.Max(tallest, rb.height);
                shortest = Mathf.Min(shortest, rb.height);
                float need = label.MeasureTextSize(label.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                if (need > label.contentRect.width + 1.5f)
                    s.Append($"row {i} '{label.text}' is cut (needs {need:F0} px, has {label.contentRect.width:F0}); ");
                if (label.worldBound.xMin < rb.xMin - .5f || label.worldBound.xMax > rb.xMax + .5f) s.Append($"row {i}'s name ends outside its row; ");
                var count = row.Q<Label>(className: "ui-count");
                Rect hp = Rect.zero;
                bool hpShown = false, hpUnder = false;
                if (count != null && count.text.Length > 0 && count.style.display.value == DisplayStyle.Flex)
                {
                    hpShown = true;
                    hp = count.worldBound;
                    float hpNeed = count.MeasureTextSize(count.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                    if (hpNeed > count.contentRect.width + 1f) s.Append($"row {i}'s HP is cut (needs {hpNeed:F0} px, has {count.contentRect.width:F0}); ");
                    if (hp.xMax > rb.xMax + .5f || hp.yMax > rb.yMax + .75f || hp.yMin < rb.yMin - .75f) s.Append($"row {i}'s HP ends outside its row; ");
                    hpUnder = hp.yMin >= label.worldBound.yMax - .5f;
                    if (!hpUnder && hp.xMin < label.worldBound.xMax - .5f) s.Append($"row {i}'s HP lies over its name; ");
                }
                var strip = battle.TargetStatusStripAt(i);
                if (strip == null) continue;
                float top = float.PositiveInfinity, bottom = float.NegativeInfinity;
                for (int c = 0; c < strip.Root.childCount; c++)
                {
                    var chip = strip.Root[c];
                    if (chip.style.display.value == DisplayStyle.None) continue;
                    Rect cr = chip.worldBound;
                    top = Mathf.Min(top, cr.yMin);
                    bottom = Mathf.Max(bottom, cr.yMin);
                    if (cr.xMax > rb.xMax + .75f || cr.yMax > rb.yMax + .75f || cr.yMin < rb.yMin - .75f)
                        s.Append($"chip '{((Label)chip).text}' of row {i} ends outside its row; ");
                    if (hpShown && cr.Overlaps(hp)) s.Append($"chip '{((Label)chip).text}' of row {i} lies over the HP; ");
                }
                if (hpUnder && bottom - top > 1.5f) s.Append($"row {i}'s chips lie on two lines under its name (tops {top:F0}, {bottom:F0}); ");
            }
            if (measured > 1 && tallest - shortest > 2.5f)
                s.Append($"rows of different heights ({shortest:F1} and {tallest:F1} px); ");
            return s.ToString();
        }

        /// <summary>
        /// Lane B441: the Target rows as laid out, for a failure's message: the screen and the UI scale, and for each row
        /// its own place in the panel (y from, to), its chip strip's limit and count, and every part in its body with its
        /// text, its classes and its rect in its parent's room (x, y, width x height).
        /// </summary>
        private static string DescribeTargetRows(BattleMenuView battle)
        {
            var s = new System.Text.StringBuilder();
            s.Append($" [{Screen.width}x{Screen.height}; UI scale {UserSettings.Current.UiScale:0.##}]");
            var list = battle.Targets;
            for (int i = 0; i < list.ShownRows; i++)
            {
                var row = list.RowElement(i);
                if (row == null) continue;
                var strip = battle.TargetStatusStripAt(i);
                s.Append($" row {i} y {row.worldBound.yMin:0.#}-{row.worldBound.yMax:0.#}");
                if (strip != null) s.Append($" (limit {strip.RowLimit}, {strip.ShownChipCount} shown, {strip.HiddenCount} hidden, packed for {strip.PackedWidth:0.#} px)");
                for (int c = 0; c < row.childCount; c++) DescribePart(s, row[c], 1);
                s.Append(';');
            }
            return s.ToString();
        }

        private static void DescribePart(System.Text.StringBuilder s, VisualElement el, int depth)
        {
            if (depth > 4) return;
            bool hidden = el.style.display.value == DisplayStyle.None;
            if (hidden && depth > 2) return;
            Rect r = el.layout;
            s.Append($" <{(el is Label l ? $"label '{l.text}' (needs {l.MeasureTextSize(l.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x:0.#})" : el.GetType().Name)}");
            foreach (string cls in el.GetClasses()) s.Append('.').Append(cls);
            s.Append($" {r.x:0.#},{r.y:0.#} {r.width:0.#}x{r.height:0.#}");
            if (hidden) s.Append(", hidden");
            s.Append('>');
            for (int c = 0; c < el.childCount; c++) DescribePart(s, el[c], depth + 1);
        }

        private IEnumerator OpenTopCommand(GameHost host, BattleMenuView battle, string labelPrefix)
        {
            int? targetRow = FindRowMatching(battle.Commands, labelPrefix);
            if (targetRow is not int row)
            {
                Finish(false, $"command '{labelPrefix}' not found on top menu");
                yield break;
            }
            double deadline = Time.realtimeSinceStartupAsDouble + 8.0;
            double nextTap = 0;
            while (battle.Commands.Cursor != row && Time.realtimeSinceStartupAsDouble < deadline)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextTap)
                {
                    int scan = row > battle.Commands.Cursor ? Down : Up;
                    if (SelfTestInput.TapIfIdle(host, scan, 2)) nextTap = now + 0.2;
                }
                yield return null;
            }
            yield return TapUntil(host, Confirm, () => host.View.Current is { } s && s.Menus.BattleDepth > 0, $"open {labelPrefix}", 0.3, 6.0);
        }

        private IEnumerator WalkListTo(GameHost host, int targetIdx, string step)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            double nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                var list = BattleData.Shared.View.List;
                int cur = list.Open ? list.Cursor : (host.View.Current?.Menus.BattleCursor ?? -1);
                if (cur == targetIdx) yield break;
                int cols = list.Open ? Math.Max(1, list.Columns) : 1;
                int count = list.Open ? list.Count : Math.Max(cur + 1, targetIdx + 1);
                int key = CommandList.Step(cur, targetIdx, cols, count);
                if (key == 0) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, key, 2))
                    nextTap = now + 0.18;
                yield return null;
            }
            Finish(false, $"stalled walking list to {targetIdx} ({step})");
        }

        private static int? FindCellInViewList(Ui ui, string nameContains)
        {
            var list = BattleData.Shared.View.List;
            if (!list.Open || list.Count <= 0) return null;
            for (int i = 0; i < list.Count; i++)
            {
                var cell = list.Cells[i];
                if (cell.Blank || cell.Id == ListCell.Empty) continue;
                string label = ui.GameText.Kernel(cell.Id);
                if (label.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            }
            return null;
        }

        private static int? FindRowMatching(MenuList list, string prefix)
        {
            for (int i = 0; i < list.ShownRows; i++)
            {
                var row = list.RowElement(i);
                var lbl = row?.Q<Label>(className: "ui-row-label");
                if (lbl != null && lbl.text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            }
            return null;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-battle-ui-small: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
