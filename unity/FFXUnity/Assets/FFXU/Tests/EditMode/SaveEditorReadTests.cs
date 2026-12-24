// FFXU (lane B543, flakes-244): the save-editor self-tests' read helper, stepped without Unity.
using System;
using System.Collections;
using FFXU.Modding;
using FFXU.Runtime;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B543: <see cref="SaveEditorRead"/>. A read that comes back without an answer is "not yet": asked again
    /// within a bound by <see cref="SaveEditorRead.Reading(GameHost, string, double, Action{JObject})"/>, never an
    /// empty object for a step to walk (release 244 threw that way and hung).
    /// </summary>
    public sealed class SaveEditorReadTests
    {
        private const double Far = 1e9;

        private static int Frames(IEnumerator steps, Func<double> now)
        {
            var stepper = new SelfTestStepper(steps);
            int frames = 0;
            while (stepper.MoveNext(out object wait, now(), Far))
            {
                Assert.That(wait, Is.Null, "a wait for the next frame");
                frames++;
            }
            Assert.That(stepper.Thrown, Is.Null, "a read that is not yet throws nothing");
            Assert.That(stepper.Ended, Is.True);
            return frames;
        }

        [Test]
        public void AReadThatIsNotYetIsAskedAgainUntilItComesBack()
        {
            int asks = 0;
            JObject got = new JObject();
            IEnumerator reading = SaveEditorRead.Reading(
                () => ++asks < 3 ? null : JObject.Parse("{\"hp\":5}"), () => 0.0, 1.0, json => got = json);
            Assert.That(Frames(reading, () => 0.0), Is.EqualTo(2), "two frames of not yet");
            Assert.That(asks, Is.EqualTo(3), "asked once per frame");
            Assert.That((int?)got["hp"], Is.EqualTo(5), "the read that came back, whole");
        }

        [Test]
        public void AReadThatNeverComesBackGivesUpAtItsBound()
        {
            double now = 0.0;
            int asks = 0;
            JObject got = new JObject();
            IEnumerator reading = SaveEditorRead.Reading(() => { asks++; return null; }, () => now += 0.25, 1.0, json => got = json);
            Assert.That(Frames(reading, () => now), Is.EqualTo(3), "asked until the second was used up");
            Assert.That(got, Is.Null, "nothing came back: the step says so in its FAIL line");
            Assert.That(asks, Is.EqualTo(4));
        }

        [Test]
        public void ASectionThatIsNotAJsonObjectIsNotYetWithAReason()
        {
            string why;
            Assert.That(SaveEditorRead.Parsed("items", "{\"held\":[1]}", out why)["held"], Is.Not.Null);
            Assert.That(why, Is.Null, "a section that read has no reason");

            foreach (string answer in new[] { "", "  ", "null", "[1,2]", "{not json", "{\"held\":" })
            {
                Assert.That(SaveEditorRead.Parsed("items", answer, out why), Is.Null, "answer '" + answer + "'");
                Assert.That(why, Is.Not.Null.And.Not.Empty, "answer '" + answer + "' says why");
            }
            Assert.That(SaveEditorRead.Parsed("items", "{not json", out why), Is.Null);
            Assert.That(why, Does.StartWith("save editor 'items': the answer is not JSON ("));
            Assert.That(SaveEditorRead.Parsed("party", "null", out why), Is.Null);
            Assert.That(why, Is.Not.Null.And.Not.Empty, "JSON null says why too");
        }

        [Test]
        public void ALongAnswerIsNamedByItsHeadOnly()
        {
            string why;
            SaveEditorRead.Parsed("gear", new string('[', 300), out why);
            Assert.That(why.Length, Is.LessThan(300), why);
            Assert.That(why, Does.EndWith("..."));
        }

        [Test]
        public void WalkingAMissingListWalksNothing()
        {
            var section = JObject.Parse("{\"tabs\":[{\"abilities\":[1,2]}],\"held\":\"not a list\"}");
            Assert.That(SaveEditorRead.Rows(section["tabs"][0], "abilities"), Has.Count.EqualTo(2));
            Assert.That(SaveEditorRead.Rows(section, "held"), Is.Empty, "not a list");
            Assert.That(SaveEditorRead.Rows(section, "ids"), Is.SameAs(SaveEditorRead.None), "no such list");
            Assert.That(SaveEditorRead.Rows(null, "tabs"), Is.SameAs(SaveEditorRead.None), "not read yet");
            Assert.That(SaveEditorRead.None, Is.Empty, "and nothing means nothing");
        }

        // An `abilities:N` answer cut off anywhere on its way to a whole one (release 244 and 245 met the first two).
        private static readonly string[] HalfBuilt =
        {
            "{}", "{\"tabs\":null}", "{\"tabs\":[]}", "{\"tabs\":[null]}", "{\"tabs\":[{}]}", "{\"tabs\":[{\"abilities\":null}]}",
            "{\"tabs\":[{\"abilities\":[null]}]}", "{\"tabs\":[{\"abilities\":[{}]}]}", "{\"tabs\":[{\"abilities\":[{\"cmd\":null}]}]}",
            "{\"tabs\":[{\"abilities\":[{\"cmd\":12311}]}]}",
        };

        [Test, TestCaseSource(nameof(HalfBuilt))]
        public void AnAbilityIsNotThereYetInAHalfBuiltRead(string json)
        {
            Assert.That(SaveEditorRead.Ability(JObject.Parse(json), 0x3017), Is.Null, json);
        }

        [Test]
        public void AnAbilityIsFoundOnWhicheverPageHoldsIt()
        {
            Assert.That(SaveEditorRead.Ability(null, 0x3017), Is.Null, "no read at all is not yet either");
            var whole = JObject.Parse("{\"tabs\":[{\"abilities\":[{\"cmd\":1,\"learned\":true}]},"
                + "{\"abilities\":[{\"cmd\":2,\"learned\":true},{\"cmd\":3,\"learned\":false}]}]}");
            Assert.That((bool?)SaveEditorRead.Ability(whole, 1)["learned"], Is.True);
            Assert.That((bool?)SaveEditorRead.Ability(whole, 3)["learned"], Is.False);
            Assert.That(SaveEditorRead.Ability(whole, 4), Is.Null, "an ability on none of the pages");
        }

        [Test]
        public void AHalfBuiltAbilitiesReadIsAskedAgainUntilTheRowIsThere()
        {
            // release 244: `Learned` read the section right after the "forget" edit
            var answers = new System.Collections.Generic.Queue<JObject>();
            answers.Enqueue(null);
            foreach (string json in HalfBuilt) answers.Enqueue(JObject.Parse(json));
            answers.Enqueue(JObject.Parse("{\"tabs\":[{\"abilities\":[{\"cmd\":12311,\"learned\":false}]}]}"));
            int notYet = answers.Count - 1;
            JObject row = null;
            IEnumerator reading = SaveEditorRead.ReadingAbility(() => answers.Dequeue(), 12311, () => 0.0, 3.0, json => row = json);
            Assert.That(Frames(reading, () => 0.0), Is.EqualTo(notYet), "a frame for each read that is not whole");
            Assert.That((bool?)row["learned"], Is.False, "the row of the read that was");
        }

        [Test, TestCaseSource(nameof(HalfBuilt))]
        public void AnAbilitiesReadThatStaysHalfBuiltGivesUpAtItsBound(string json)
        {
            double now = 0.0;
            JObject row = new JObject();
            IEnumerator reading = SaveEditorRead.ReadingAbility(() => JObject.Parse(json), 12311, () => now += 0.25, 3.0, got => row = got);
            Assert.That(Frames(reading, () => now), Is.EqualTo(11), "asked until the three seconds were used up");
            Assert.That(row, Is.Null, "the step then ends in its FAIL line");
        }

        [Test]
        public void WithoutAGameThereIsNoReadAndNothingToSay()
        {
            Assert.That(SaveEditorRead.Section(null, "party"), Is.Null, "no host");
            Assert.That(SaveEditorRead.Why(null), Is.Empty, "no host, no reason");
        }
    }
}
