// FFXU (lane B526 review): census of the battle results' spoils row. No name may be elided or wrapped past its box,
// whichever columns show: Stolen alone (the owner's 1920x1080 still cut "Sleeping Pow…" while Items and Equipment won
// stood empty), Stolen + Equipment won (three columns), or drops + Equipment won. Names come from FFXU's own text
// readers (the kernel tables the game folder holds) and are never written to a file; the made-up cases need no game.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class ResultsNameCensusTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const uint ResultsMask = 0x20000;
        private const int Potion = 0x2000, Tonic = 0x2001;
        private static readonly (int W, int H)[] Screens = { (1280, 720), (1920, 1080), (2738, 1338) };

        private enum Spoils { StolenOnly, StolenAndGear, DropsAndGear, StolenDropsGear }

        private sealed class Names
        {
            internal string Item = "", Stolen = "", Gear = "", Thief = "";
        }

        private static (BattleEnd end, BattleView view, Snapshot snap, UiText text) Stage(Spoils kind, Names n)
        {
            var text = new UiText { DecodeOverrideForTest = (bytes, _) => Encoding.UTF8.GetString(bytes) };
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[Potion] = n.Item;
            kernel[Tonic] = n.Stolen;
            bool drops = kind == Spoils.DropsAndGear || kind == Spoils.StolenDropsGear;
            bool gear = kind != Spoils.StolenOnly;
            bool steals = kind != Spoils.DropsAndGear;
            var end = new BattleEnd { Open = true, State = 0x13, GilWon = 500, GilStep = 1, Ap = new byte[72] };
            for (short c = 0; c < 3; c++) end.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            if (drops) end.Items.Add(new ItemStack { Slot = 0, Id = Potion, Count = 2 });
            if (gear)
            {
                end.GearSpoils.Add(new GearSpoil { Used = true, Id = 0x7000, NameId = 100, Character = 6 });
                var table = (Dictionary<long, string>)typeof(UiText).GetField("_gear", Any)!.GetValue(text)!;
                table[FfxGame.GearRecord(end.GearSpoils[0])] = n.Gear;
            }
            var view = new BattleView { CharacterCount = 7 };
            for (int c = 0; c < 7; c++) view.Growth[c] = new GrowthInfo { Ap = 1000, NextAp = 5000, Levels = 20, Spent = 0 };
            if (steals)
            {
                view.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = Tonic, Count = 3, Gil = 0 };
                view.StolenCount = 1;
            }
            var snap = new Snapshot { Save = new Save { Valid = true, Gil = 123456 } };
            snap.Menus.MainMask = ResultsMask;
            snap.Menus.BattleEnd = end;
            foreach (var name in new[] { n.Thief, "Yuna", "Auron" })
                snap.Save.Members.Add(new PartyMember { Name = Encoding.UTF8.GetBytes(name) });
            return (end, view, snap, text);
        }

        private static float Width(Label label, string text) =>
            label.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;

        /// <summary>Lays the results out at the screen size and checks every name label of the spoils row whole.
        /// Returns the problems (empty when none).</summary>
        private static List<string> Check(BattleMenuListFitTests.LayoutHost host, int w, int h, Spoils kind, Names n, string where)
        {
            var problems = new List<string>();
            var go = new GameObject("results-name-census-ui");
            try
            {
                var ui = go.AddComponent<Ui>();
                BattleEndView.SuppressBackdrop = true;
                SpoilsModelStage.SuppressRender = true;
                using var view = new BattleEndView(host.Root, ui);
                var (end, bv, snap, text) = Stage(kind, n);
                view.Staged = end;
                view.StagedView = bv;
                if (kind != Spoils.StolenOnly)
                {
                    view.StagedGearRecords = new byte[24];
                    view.StagedGearRecords[1] = 0x70;
                    view.StagedGearRecords[2] = 100; view.StagedGearRecords[4] = 6; view.StagedGearRecords[9] = 4;
                }
                for (int f = 0; f < 24; f++) { view.Render(snap, text); view.Tick(1f / 30f); host.LayoutAt(w, h, 1f); }
                if (!view.SpoilsFit) problems.Add($"{where}: spoils do not fit: {view.SpoilsFitReport}");
                void Whole(Label? label, string expected, string what)
                {
                    if (label == null) { problems.Add($"{where}: {what} label missing"); return; }
                    if (label.text != expected) problems.Add($"{where}: {what} reads '{label.text}', expected '{expected}'");
                    float need = Width(label, expected), room = label.contentRect.width;
                    if (need > room + 1.5f) problems.Add($"{where}: {what} '{expected}' needs {need:0} px, has {room:0}");
                }
                if (kind != Spoils.DropsAndGear)
                {
                    var rows = view.StolenElement.Query(className: "br-stolen-row").ToList();
                    rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
                    if (rows.Count != 1) problems.Add($"{where}: {rows.Count} stolen rows");
                    else
                    {
                        Whole(rows[0].Q<Label>(className: "br-stolen-name"), n.Stolen, "stolen name");
                        Whole(rows[0].Q<Label>(className: "br-stolen-thief"), n.Thief, "thief");
                    }
                }
                if (kind == Spoils.DropsAndGear || kind == Spoils.StolenDropsGear)
                    Whole(view.ItemRowElement(0)?.Q<Label>(className: "br-item-name"), n.Item, "item name");
                if (kind != Spoils.StolenOnly)
                {
                    var probe = view.GearColumn.Q<Label>(className: "br-gear-probe");
                    var name = view.GearColumn.Q<Label>(className: "ui-copy");
                    if (probe == null || name == null) problems.Add($"{where}: gear label missing");
                    else
                    {
                        float need = Width(probe, n.Gear), room = name.layout.width;
                        bool one = need <= room + 1f;
                        if (!one && !view.GearRowTwoLine(0)) problems.Add($"{where}: gear '{n.Gear}' needs {need:0} px, has {room:0}, not two-line");
                        else if (!one && need > 2f * room - 8f) problems.Add($"{where}: gear '{n.Gear}' needs {need:0} px, past two lines of {room:0}");
                    }
                }
                // the three columns only for stolen + gear; Stolen alone shares the width, never a 220 px sliver
                var stolen = view.StolenElement.worldBound;
                if (kind == Spoils.StolenOnly && stolen.width < view.SpoilsElement.worldBound.width * 0.2f)
                    problems.Add($"{where}: the Stolen card is only {stolen.width:0} px of {view.SpoilsElement.worldBound.width:0}");
            }
            finally
            {
                BattleEndView.SuppressBackdrop = false;
                SpoilsModelStage.SuppressRender = false;
                UnityEngine.Object.DestroyImmediate(go);
            }
            return problems;
        }

        [Test]
        public void MadeUpLongNamesAreWholeInEveryColumnShapeAtEverySize()
        {
            var n = new Names
            {
                // about as wide as the widest real names (the census below measures those); a 40-letter name
                // fits no shape of this row, so it would test nothing but the ellipsis
                Item = "Supreme Elixir Chorus",
                Stolen = "Sleeping Powder Plus",
                Gear = "Detector Ultra Longname Guardian Spear of Kimahri",
                Thief = "Kimahri Ronso The Longnamed",
            };
            var all = new List<string>();
            using var host = new BattleMenuListFitTests.LayoutHost();
            foreach (var (w, h) in Screens)
                foreach (Spoils kind in Enum.GetValues(typeof(Spoils)))
                    all.AddRange(Check(host, w, h, kind, n, $"{kind} {w}x{h}"));
            Assert.That(all, Is.Empty, string.Join("\n", all));
        }

        private static List<string> Labels(string gameDir, string language, string table)
        {
            var state = new KernelEditorState();
            state.LoadRowsJson(FfxGame.EditorCallJson(gameDir, null, language, "{\"op\":\"kernel.rows\",\"table\":\"" + table + "\"}"));
            var seen = new HashSet<string>();
            var list = new List<string>();
            foreach (var row in state.Rows)
            {
                string s = FFXU.Runtime.UI.MessageView.StripTags(row.Label).Trim();
                if (s.Length > 1 && !s.StartsWith("#", StringComparison.Ordinal) && seen.Add(s)) list.Add(s);
            }
            return list;
        }

        /// <summary>The names of <paramref name="all"/> that measure widest (a name's width, not its length), at most <paramref name="take"/>.</summary>
        private static List<string> Widest(Label measure, List<string> all, int take)
        {
            var scored = new List<(float w, string s)>();
            foreach (var s in all) scored.Add((Width(measure, s), s));
            scored.Sort((a, b) => b.w.CompareTo(a.w));
            var r = new List<string>();
            for (int i = 0; i < scored.Count && i < take; i++) r.Add(scored[i].s);
            return r;
        }

        [Test]
        public void TheLongestItemGearAndCharacterNamesOfEveryLanguageAreWhole()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("FFX_GAME_DIR not available in this test environment");
            var problems = new List<string>();
            var log = new StringBuilder();
            int checks = 0;
            using var host = new BattleMenuListFitTests.LayoutHost(cjkFallbacks: true);
            var measure = new Label();
            measure.style.fontSize = 18;
            host.Root.Add(measure);
            host.LayoutAt(1920, 1080, 1f);
            foreach (string language in GameSettings.GameLanguages)
            {
                bool cjk = language == "jp" || language == "kr" || language == "ch";
                if (cjk && !host.HasCjkFallbacks) { log.Append(language).Append(": skipped, no CJK font here\n"); continue; }
                var items = Labels(gameDir!, language, "item");
                var gear = Labels(gameDir!, language, "w_name");
                var chars = Labels(gameDir!, language, "ply_save");
                Assert.That(items.Count, Is.GreaterThan(50), $"{language}: items read");
                Assert.That(gear.Count, Is.GreaterThan(5), $"{language}: gear names read");
                Assert.That(chars.Count, Is.GreaterThan(5), $"{language}: character names read");
                var wi = Widest(measure, items, 2);
                var wg = Widest(measure, gear, 2);
                var wc = Widest(measure, chars, 1);
                log.Append(language).Append(": ").Append(items.Count).Append(" items, ").Append(gear.Count).Append(" gear, ")
                    .Append(chars.Count).Append(" characters\n");
                var n = new Names { Item = wi[0], Stolen = wi[1], Gear = wg[0], Thief = wc[0] };
                foreach (var (w, h) in Screens)
                    foreach (Spoils kind in Enum.GetValues(typeof(Spoils)))
                    {
                        problems.AddRange(Check(host, w, h, kind, n, $"{language} {kind} {w}x{h}"));
                        checks++;
                    }
            }
            TestContext.WriteLine(log.ToString());
            Assert.That(checks, Is.GreaterThan(0), "no language was checked");
            Assert.That(problems, Is.Empty, $"{checks} layouts:\n" + string.Join("\n", problems));
        }
    }
}
