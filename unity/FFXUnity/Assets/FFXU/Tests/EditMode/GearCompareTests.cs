using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using M = FFXU.Runtime.UI.Battle.GearCompareModel;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B80: the battle gear comparison: what the pane marks (abilities added, dropped and kept, empty slots),
    /// the worn piece under the cursor, weapons against armour, and the view's version 4 block. Made-up ids and values
    /// only.
    /// </summary>
    public sealed class GearCompareTests
    {
        private const int Empty = GearPiece.EmptyAbility;

        private static void Set(GearPiece p, int id, int kind, int formula, int power, int crit, int slots, params int[] abilities)
        {
            p.Id = id; p.Kind = kind; p.Formula = formula; p.Power = power; p.Crit = crit; p.Slots = slots; p.Name = 0x100 + id;
            for (int i = 0; i < 4; i++) p.Abilities[i] = i < abilities.Length ? abilities[i] : Empty;
        }

        private static GearCompare Weapons()
        {
            var c = new GearCompare { Open = true, Kind = GearPiece.Weapon, HasSelected = true, HasWorn = true };
            Set(c.Worn, 0x5003, 0, 1, 16, 3, 2, 0x8001, 0x8002);
            Set(c.Selected, 0x5005, 0, 1, 20, 3, 4, 0x8002, 0x8007, 0x8009);
            return c;
        }

        [Test]
        public void AbilitiesTheSelectedPieceAddsDropsAndKeepsAreMarked()
        {
            var m = new M();
            Assert.That(m.From(Weapons()), Is.True);
            Assert.That(m.Shown && !m.OnWorn, Is.True);
            // worn: 8001 only it has (dropped), 8002 both (kept); its two slots are both filled, so no empty slot
            Assert.That(M.Describe(m.Worn), Is.EqualTo("-8001,8002,-,-"));
            // selected: 8002 kept, 8007 and 8009 added, its fourth slot empty (four slots, three filled)
            Assert.That(M.Describe(m.Selected), Is.EqualTo("8002,+8007,+8009,empty"));
            Assert.That((m.WornName, m.SelectedName), Is.EqualTo((0x100L + 0x5003, 0x100L + 0x5005)));
        }

        [Test]
        public void EmptySlotsShowAsEmptySlotsAndSlotsPastTheCountAsNone()
        {
            var c = Weapons();
            Set(c.Worn, 0x5003, 0, 1, 16, 3, 3);
            Set(c.Selected, 0x5005, 0, 1, 16, 3, 1, 0x8001);
            var m = new M();
            m.From(c);
            Assert.That(M.Describe(m.Worn), Is.EqualTo("empty,empty,empty,-"), "three empty slots, no fourth");
            Assert.That(M.Describe(m.Selected), Is.EqualTo("+8001,-,-,-"));
            // the treasure records' 0 is an empty slot too
            Set(c.Worn, 0x5003, 0, 1, 16, 3, 2, 0, 0x8001);
            m.From(c);
            Assert.That(M.Describe(m.Worn), Is.EqualTo("empty,8001,-,-"));
        }

        [Test]
        public void TheWornPieceUnderTheCursorIsNotComparedWithItself()
        {
            var c = Weapons();
            c.Selected.CopyFrom(c.Worn);
            c.OnWorn = true;
            var m = new M();
            m.From(c);
            Assert.That(m.OnWorn, Is.True);
            Assert.That(M.Describe(m.Worn), Is.EqualTo("8001,8002,-,-"), "plain: nothing added or dropped");
            Assert.That(m.PowerDiffers || m.CritDiffers, Is.False);
        }

        [Test]
        public void WeaponStatsShowOnlyWhenTheyDifferAndArmourHasNoPower()
        {
            var m = new M();
            m.From(Weapons());
            Assert.That((m.PowerDiffers, m.WornPower, m.SelectedPower, m.CritDiffers), Is.EqualTo((true, 16, 20, false)));
            Assert.That(m.UnusualFormula, Is.Zero, "the usual formula says nothing");
            // armour: power never compared, the crit bonus is
            var a = Weapons();
            a.Kind = GearPiece.Armor;
            Set(a.Worn, 0x5009, 1, 0, 0, 1, 1, 0x8010);
            Set(a.Selected, 0x500a, 1, 0, 0, 2, 2, 0x8010, 0x8011);
            m.From(a);
            Assert.That((m.PowerDiffers, m.CritDiffers, m.UnusualFormula), Is.EqualTo((false, true, 0)));
            Assert.That(M.Describe(m.Selected), Is.EqualTo("8010,+8011,-,-"));
        }

        [Test]
        public void AnUnusualFormulaIsNamedAndOneLostIsSaid()
        {
            var c = Weapons();
            c.Selected.Formula = 2;
            var m = new M();
            m.From(c);
            Assert.That(m.UnusualFormula, Is.EqualTo(2));
            Assert.That(M.FormulaWords(2), Is.EqualTo("Ignores defence"));
            Assert.That(M.FormulaWords(1), Is.Null);
            Assert.That(M.FormulaWords(0x7f), Is.EqualTo("Damage formula 127"), "an unknown one still says something");
            // the worn one ignored defence, the selected one doesn't: the loss is said
            c.Selected.Formula = 1; c.Worn.Formula = 2;
            m.From(c);
            Assert.That((m.UnusualFormula, m.LostFormula), Is.EqualTo((0, 2)));
        }

        [Test]
        public void NothingWornOrAFreeSlotSelectedStillShowsTheOtherSide()
        {
            var c = Weapons();
            c.HasWorn = false;
            var m = new M();
            m.From(c);
            Assert.That(m.Shown, Is.True);
            Assert.That(M.Describe(m.Selected), Is.EqualTo("8002,8007,8009,empty"), "nothing to compare with: plain");
            c.HasWorn = true; c.HasSelected = false;
            m.From(c);
            Assert.That((m.Shown, m.HasSelected, M.Describe(m.Worn)), Is.EqualTo((true, false, "8001,8002,-,-")));
            c.HasWorn = false;
            m.From(c);
            Assert.That(m.Shown, Is.False, "neither piece: no pane");
        }

        [Test]
        public void TheStatsLineIsBetterOnlyWhenNothingGetsWorse()
        {
            var c = Weapons();
            var m = new M();
            m.From(c);
            Assert.That(m.StatsUp, Is.True, "power up, crit the same");
            c.Selected.Crit = 1;
            m.From(c);
            Assert.That((m.PowerDiffers, m.CritDiffers, m.StatsUp), Is.EqualTo((true, true, false)), "power up but crit down");
            c.Selected.Power = 10; c.Selected.Crit = 3;
            m.From(c);
            Assert.That(m.StatsUp, Is.False, "power down");
        }

        [Test]
        public void BothUnusualFormulasAreNamedWhenOneWouldBeLost()
        {
            var c = Weapons();
            c.Selected.Formula = 2; c.Worn.Formula = 0x17;
            var m = new M();
            m.From(c);
            Assert.That(m.FormulaLine, Is.EqualTo("Ignores defence · Loses: Always 9999 damage"));
            c.Worn.Formula = 1;
            m.From(c);
            Assert.That(m.FormulaLine, Is.EqualTo("Ignores defence"));
            c.Selected.Formula = 1;
            m.From(c);
            Assert.That(m.FormulaLine, Is.Empty);
        }

        [Test]
        public void ThePanesStyleSheetImportsWithoutErrors()
        {
            // a USS error drops the whole sheet in the player (a `~` selector once did: the pane lost its styling)
            var sheet = UnityEngine.Resources.Load<UnityEngine.UIElements.StyleSheet>("ffxu-gear-compare");
            Assert.That(sheet, Is.Not.Null);
            Assert.That(sheet.importedWithErrors, Is.False, "ffxu-gear-compare.uss has import errors");
            Assert.That(sheet.importedWithWarnings, Is.False, "ffxu-gear-compare.uss has import warnings");
        }

        // the pane's place: made-up boxes in a 1400 x 760 safe area, the window at the bottom-left corner
        private static readonly UnityEngine.Vector2 Safe = new(1400, 760), Pane = new(360, 200);
        private static readonly UnityEngine.Rect Window = new(24, 500, 300, 236), Help = new(24, 440, 600, 48);

        [Test]
        public void ThePaneGoesBesideTheWindowWhenThereIsRoom()
        {
            var party = new UnityEngine.Rect(900, 590, 476, 146);
            var fit = GearPlacement.Fit(Safe, Pane, 24, 12, Window, Help, party, default);
            Assert.That(fit, Is.Not.Null);
            Assert.That((fit!.Value.Pos.x, fit.Value.Pos.y, fit.Value.Scale, fit.Value.Where), Is.EqualTo((336f, 536f, 1f, "beside")));
        }

        [Test]
        public void APartyPanelInTheWayRaisesThePaneAboveIt()
        {
            // the party panel starts 150 right of the window (a large interface scale): the pane goes over the field
            var party = new UnityEngine.Rect(474, 590, 900, 146);
            var ctb = new UnityEngine.Rect(1300, 24, 76, 400);
            var fit = GearPlacement.Fit(Safe, Pane, 24, 12, Window, default, party, ctb);
            Assert.That(fit, Is.Not.Null);
            var (pos, scale, where) = fit!.Value;
            Assert.That((pos.x, pos.y, scale, where), Is.EqualTo((336f, 378f, 1f, "raised")));
            var box = new UnityEngine.Rect(pos, Pane * scale);
            Assert.That(box.Overlaps(party) || box.Overlaps(Window) || box.Overlaps(ctb), Is.False);
        }

        [Test]
        public void ThePaneShrinksOnlyAsFarAsItMustAndHidesWhenNothingIsClear()
        {
            // a short safe area: full size fits nowhere, 80% fits beside the window
            var shortSafe = new UnityEngine.Vector2(1400, 400);
            var window = new UnityEngine.Rect(24, 200, 300, 176);
            var fit = GearPlacement.Fit(shortSafe, new UnityEngine.Vector2(360, 440), 24, 12, window, default, default, default);
            Assert.That(fit, Is.Not.Null);
            Assert.That(fit!.Value.Scale, Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(fit.Value.Where, Is.EqualTo("beside 80%"));
            // the party panel right against the window, a bar over the help box's left: no place, hidden
            var party = new UnityEngine.Rect(330, 24, 1046, 712);
            var bar = new UnityEngine.Rect(24, 24, 300, 404);
            Assert.That(GearPlacement.Fit(Safe, Pane, 24, 12, Window, Help, party, bar), Is.Null);
        }

        [Test]
        public void TheModelChangesOnlyWhenTheComparisonDoes()
        {
            var m = new M();
            var c = Weapons();
            Assert.That(m.From(c), Is.True);
            Assert.That(m.From(c), Is.False, "the same comparison: nothing to redraw");
            c.Selected.Abilities[3] = 0x8004;
            Assert.That(m.From(c), Is.True);
            Assert.That(M.Describe(m.Selected), Is.EqualTo("8002,+8007,+8009,+8004"));
        }
    }
}
