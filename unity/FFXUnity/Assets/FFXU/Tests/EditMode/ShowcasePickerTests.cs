// Lane B414 (loading-showcase-models): the showcase picker's three resident pools, its seeded pose start, and
// the loading view's borrow/return pairing with AeonModelCache.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Setup;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ShowcasePickerTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class OtherBorrower : IAeonBorrower { }

        /// <summary>A library that is only its table of loaded models: nothing here asks the game for anything.</summary>
        private static ClassicLibrary LibraryWith(params string[] held)
        {
            var library = (ClassicLibrary)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary));
            var assets = new Dictionary<(string, string), Task<ClassicLibrary.Asset?>>();
            foreach (string model in held)
                assets[("chr", model)] = Task.FromResult<ClassicLibrary.Asset?>(
                    (ClassicLibrary.Asset)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary.Asset)));
            typeof(ClassicLibrary).GetField("_assets", Fields)!.SetValue(library, assets);
            return library;
        }

        private static readonly UnityEngine.Mesh SynthMesh = MakeSynthMesh();

        private static UnityEngine.Mesh MakeSynthMesh()
        {
            var mesh = new UnityEngine.Mesh
            {
                vertices = new[]
                {
                    new UnityEngine.Vector3(-0.5f, 0, 0), new UnityEngine.Vector3(0.5f, 0, 0), new UnityEngine.Vector3(0, 1, 0),
                },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static ClassicLibrary.Instance MakeSynth(string name)
        {
            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Unlit") ?? UnityEngine.Shader.Find("Sprites/Default");
            var go = new UnityEngine.GameObject(name);
            go.AddComponent<UnityEngine.MeshFilter>().sharedMesh = SynthMesh;
            var mr = go.AddComponent<UnityEngine.MeshRenderer>();
            mr.sharedMaterial = new UnityEngine.Material(shader);
            var inst = new ClassicLibrary.Instance(go);
            inst.Parts.Add(new ClassicLibrary.Part(mr, SynthMesh, default, 0, 0));
            return inst;
        }

        private static List<(string Model, ShowcasePicker.Pool Pool)> Draw(ShowcasePicker picker, ClassicLibrary library, ShowcaseMemory memory, int count)
        {
            var picks = new List<(string, ShowcasePicker.Pool)>();
            for (int i = 0; i < count; i++)
            {
                if (picker.Peek(library, memory) is not { } pick) break;
                picks.Add((pick.Model, pick.Pool));
                picker.Commit(pick);
            }
            return picks;
        }

        [Test]
        public void ThePickerRotatesThroughAllThreePoolsAndNeverRepeats()
        {
            var memory = new ShowcaseMemory();
            memory.Note(new[]
            {
                new Actor { Slot = 0, Model = "w041", Parent = 1 },
                new Actor { Slot = 1, Model = "f002" },
            }, _ => "Brotherhood");
            var library = LibraryWith("w041", "f002");
            try
            {
                Assert.That(AeonModelCache.RegisterForTest("s001", MakeSynth("s001")), Is.True);
                Assert.That(AeonModelCache.RegisterForTest("s002", MakeSynth("s002")), Is.True);
                Assert.That(PartyModelCache.RegisterForTest("c001", MakeSynth("c001")), Is.True);
                Assert.That(PartyModelCache.RegisterForTest("c002", MakeSynth("c002")), Is.True);
                var picks = Draw(new ShowcasePicker(20261215), library, memory, 60);
                Assert.That(picks.Count, Is.EqualTo(60), "every draw finds a model while all pools have one");
                for (int i = 1; i < picks.Count; i++)
                    Assert.That(picks[i].Item1, Is.Not.EqualTo(picks[i - 1].Item1), $"draw {i} never repeats the model before it");
                var pools = picks.Select(p => p.Item2).Distinct().ToHashSet();
                Assert.That(pools, Is.SupersetOf(new[] { ShowcasePicker.Pool.Gear, ShowcasePicker.Pool.Aeons, ShowcasePicker.Pool.Party }),
                    "all three resident pools are drawn from");
                Assert.That(picks.Where(p => p.Item2 == ShowcasePicker.Pool.Aeons).Select(p => p.Item1).Distinct(),
                    Is.SupersetOf(new[] { "s001", "s002" }), "both staged aeons are drawn");
                Assert.That(picks.Where(p => p.Item2 == ShowcasePicker.Pool.Party).Select(p => p.Item1).Distinct(),
                    Is.SupersetOf(new[] { "c001", "c002" }), "both staged party members are drawn");
            }
            finally
            {
                AeonModelCache.ResetForTests();
                PartyModelCache.ResetForTests();
            }
        }

        [Test]
        public void ThePickerSkipsUnreadyAndBusyAeons()
        {
            var memory = new ShowcaseMemory();
            memory.Note(new[] { new Actor { Slot = 0, Model = "w041", Parent = 1 } }, _ => "");
            var library = LibraryWith("w041");
            try
            {
                // no aeons staged: every pick comes from gear only
                var noAeons = Draw(new ShowcasePicker(7), library, memory, 40);
                Assert.That(noAeons, Is.Not.Empty);
                Assert.That(noAeons.Any(p => p.Item2 == ShowcasePicker.Pool.Aeons), Is.False, "an unstaged aeon is never drawn");

                // staged but borrowed by another preview: still never drawn
                Assert.That(AeonModelCache.RegisterForTest("s001", MakeSynth("s001")), Is.True);
                var holder = new OtherBorrower();
                Assert.That(AeonModelCache.TryBorrow("s001", holder, out var borrowed) && borrowed != null, Is.True);
                var whileBusy = Draw(new ShowcasePicker(7), library, memory, 40);
                Assert.That(whileBusy.Where(p => p.Item1 == "s001"), Is.Empty, "a busy aeon is skipped, not stolen");
                Assert.That(AeonModelCache.IsFree("s001"), Is.False, "the other borrower still holds it");

                // returned: the picker can draw it again (the same borrower puts it back)
                AeonModelCache.Return(borrowed, holder);
                Assert.That(AeonModelCache.IsFree("s001"), Is.True);
                var afterReturn = Draw(new ShowcasePicker(7), library, memory, 60);
                Assert.That(afterReturn.Any(p => p.Item1 == "s001"), Is.True, "a returned aeon rejoins the pool");
            }
            finally { AeonModelCache.ResetForTests(); }
        }

        [Test]
        public void ThePickerSkipsABusyPartyMember()
        {
            var memory = new ShowcaseMemory();
            memory.Note(new[] { new Actor { Slot = 0, Model = "w041", Parent = 1 } }, _ => "");
            var library = LibraryWith("w041");
            try
            {
                Assert.That(PartyModelCache.RegisterForTest("c001", MakeSynth("c001")), Is.True);
                var holder = new OtherBorrower();
                Assert.That(PartyModelCache.TryBorrow("c001", holder, out var borrowed) && borrowed != null, Is.True);
                var whileBusy = Draw(new ShowcasePicker(7), library, memory, 40);
                Assert.That(whileBusy.Where(p => p.Item1 == "c001"), Is.Empty, "a busy party member is skipped, not stolen");
                Assert.That(PartyModelCache.IsFree("c001"), Is.False, "the other borrower still holds it");
                PartyModelCache.Return(borrowed, holder);
                Assert.That(PartyModelCache.IsFree("c001"), Is.True);
                var afterReturn = Draw(new ShowcasePicker(7), library, memory, 60);
                Assert.That(afterReturn.Any(p => p.Item1 == "c001"), Is.True, "a returned party member rejoins the pool");
            }
            finally { PartyModelCache.ResetForTests(); }
        }

        [Test]
        public void TheWholePartyStagesInItsCache()
        {
            try
            {
                foreach (string model in PartyModelCache.PartyModels)
                    Assert.That(PartyModelCache.RegisterForTest(model, MakeSynth(model)), Is.True, $"{model} stages");
                Assert.That(PartyModelCache.ReadyCount, Is.EqualTo(PartyModelCache.PartyModels.Length),
                    "all seven party members sit ready in the resident cache");
                foreach (string model in PartyModelCache.PartyModels)
                {
                    Assert.That(PartyModelCache.HasReady(model), Is.True, $"{model} is ready");
                    Assert.That(PartyModelCache.IsFree(model), Is.True, $"{model} is free");
                }
            }
            finally { PartyModelCache.ResetForTests(); }
        }

        [Test]
        public void ThePickerDrawsNothingWhenNothingIsResident()
        {
            var library = LibraryWith();
            var picker = new ShowcasePicker(3);
            Assert.That(picker.Peek(library, new ShowcaseMemory()), Is.Null, "no pools, no pick: the list alone");
        }

        [Test]
        public void ASeededPoseStartRepeatsAndStaysInsideTheLoop()
        {
            var clip = new ReserveIdle.Clip(frames: 90, bones: 5, fps: 30f, values: new float[90 * 5 * ReserveIdle.Clip.Stride]);
            Assert.That(clip.Length, Is.EqualTo(3f).Within(1e-4));
            float a = LoadingView.PoseAge(clip, new System.Random(7));
            float b = LoadingView.PoseAge(clip, new System.Random(7));
            Assert.That(a, Is.EqualTo(b), "the same seed draws the same start");
            Assert.That(a, Is.InRange(0f, clip.Length), "the start is inside the loop");
            for (int seed = 0; seed < 60; seed++)
            {
                float age = LoadingView.PoseAge(clip, new System.Random(seed));
                Assert.That(age, Is.InRange(0f, clip.Length), $"seed {seed} stays inside the loop");
            }
            var starts = Enumerable.Range(0, 60).Select(s => LoadingView.PoseAge(clip, new System.Random(s))).Distinct().ToList();
            Assert.That(starts.Count, Is.GreaterThan(10), "different seeds give different poses");
        }

        [Test]
        public void NoShowcaseChoosesAndStagesNothing()
        {
            var memory = new ShowcaseMemory();
            memory.Note(new[] { new Actor { Slot = 0, Model = "w041", Parent = 1 } }, _ => "");
            var library = LibraryWith("w041");
            bool was = LoadingView.NoShowcase;
            LoadingView.NoShowcase = true;
            var root = new VisualElement();
            var view = new LoadingView(root);
            try
            {
                view.ChooseForTest(library, memory);
                Assert.That(view.ShowcaseShown, Is.Empty, "--no-showcase: the list alone, no model");
                Assert.That(view.PickPool, Is.Empty);
                Assert.That(library.Held("chr", "w041"), Is.Not.Null, "the held model is untouched");
            }
            finally
            {
                LoadingView.NoShowcase = was;
                view.Dispose();
            }
        }

        [Test]
        public void ABorrowedAeonGoesBackWhenTheScreenHides()
        {
            try
            {
                Assert.That(AeonModelCache.RegisterForTest("s001", MakeSynth("s001")), Is.True);
                var root = new VisualElement();
                var view = new LoadingView(root);
                Assert.That(AeonModelCache.TryBorrow("s001", view, out var entry) && entry != null, Is.True);
                view.StageAeonForTest(entry!, "s001");
                Assert.That(entry!.Borrower, Is.SameAs(view), "the loading screen holds the borrow while it shows");
                Assert.That(AeonModelCache.IsFree("s001"), Is.False);
                view.Dispose(); // the screen hides (or the run ends): the borrow must go back
                Assert.That(entry.Borrower, Is.Null, "the aeon is returned when the screen hides");
                Assert.That(entry.Pivot.activeSelf, Is.False, "the returned entry parks at zero work again");
                Assert.That(AeonModelCache.IsFree("s001"), Is.True);
                // the Aeons page or an enemy preview can borrow it again, and puts it back the same way
                var againBorrower = new OtherBorrower();
                Assert.That(AeonModelCache.TryBorrow("s001", againBorrower, out var again) && again != null, Is.True);
                AeonModelCache.Return(again, againBorrower);
                Assert.That(AeonModelCache.IsFree("s001"), Is.True);
            }
            finally { AeonModelCache.ResetForTests(); }
        }

        [Test]
        public void ABorrowedPartyMemberGoesBackWhenTheScreenHides()
        {
            try
            {
                Assert.That(PartyModelCache.RegisterForTest("c001", MakeSynth("c001")), Is.True);
                var root = new VisualElement();
                var view = new LoadingView(root);
                Assert.That(PartyModelCache.TryBorrow("c001", view, out var entry) && entry != null, Is.True);
                view.StageAeonForTest(entry!, "c001");
                Assert.That(entry!.Borrower, Is.SameAs(view), "the loading screen holds the borrow while it shows");
                Assert.That(PartyModelCache.IsFree("c001"), Is.False);
                view.Dispose(); // the screen hides (or the run ends): the borrow must go back to the party cache
                Assert.That(entry.Borrower, Is.Null, "the party member is returned when the screen hides");
                Assert.That(entry.Pivot.activeSelf, Is.False, "the returned entry parks at zero work again");
                Assert.That(PartyModelCache.IsFree("c001"), Is.True);
                // the party picker or a menu view can borrow it again, and puts it back the same way
                var againBorrower = new OtherBorrower();
                Assert.That(PartyModelCache.TryBorrow("c001", againBorrower, out var again) && again != null, Is.True);
                PartyModelCache.Return(again, againBorrower);
                Assert.That(PartyModelCache.IsFree("c001"), Is.True);
            }
            finally { PartyModelCache.ResetForTests(); }
        }

        // ---- review of lane B414 -----------------------------------------------------------------------------

        [Test]
        public void AScreenHiddenAfterTheCacheWasDisposedReturnsNothingAndThrowsNothing()
        {
            var root = new VisualElement();
            var view = new LoadingView(root);
            try
            {
                Assert.That(PartyModelCache.RegisterForTest("c002", MakeSynth("c002")), Is.True);
                Assert.That(PartyModelCache.TryBorrow("c002", view, out var entry) && entry != null, Is.True);
                view.StageAeonForTest(entry!, "c002");
                PartyModelCache.ResetForTests(); // world teardown while the screen still holds the borrow
                Assert.That(entry!.Pivot == null, Is.True, "the cache destroyed its staged instance");
                Assert.DoesNotThrow(() => view.Dispose(), "hiding after teardown must not touch the destroyed entry");
                Assert.That(PartyModelCache.IsFree("c002"), Is.False, "nothing is staged again by the late return");
            }
            finally { PartyModelCache.ResetForTests(); }
        }

        private static FFXU.Api.Save SaveWithJoined(params int[] joined)
        {
            var save = new FFXU.Api.Save { Valid = true };
            for (int i = 0; i < 18; i++)
                save.Members.Add(new FFXU.Api.PartyMember { Index = (byte)i, Joined = Array.IndexOf(joined, i) >= 0 });
            return save;
        }

        [Test]
        public void TheJoinedMaskIsReadFromTheSave()
        {
            Assert.That(ShowcasePicker.JoinedMask(null), Is.EqualTo(0u), "no save: nobody");
            Assert.That(ShowcasePicker.JoinedMask(new FFXU.Api.Save { Valid = false }), Is.EqualTo(0u), "unreadable: nobody");
            uint mask = ShowcasePicker.JoinedMask(SaveWithJoined(0, 4, 8));
            Assert.That(mask, Is.EqualTo((1u << 0) | (1u << 4) | (1u << 8)));
            Assert.That(ShowcasePicker.CharacterOf("c005", ShowcasePicker.Pool.Party), Is.EqualTo(4), "Wakka is character 4");
            Assert.That(ShowcasePicker.CharacterOf("s001", ShowcasePicker.Pool.Aeons), Is.EqualTo(8), "Valefor is character 8");
            Assert.That(ShowcasePicker.CharacterOf("s011", ShowcasePicker.Pool.Aeons), Is.EqualTo(17), "Mindy is character 17");
            Assert.That(ShowcasePicker.CharacterOf("w041", ShowcasePicker.Pool.Gear), Is.EqualTo(-1));
        }

        [Test]
        public void APartyMemberOrAeonNotJoinedYetIsNeverDrawn()
        {
            var library = LibraryWith();
            try
            {
                Assert.That(PartyModelCache.RegisterForTest("c001", MakeSynth("c001")), Is.True);
                Assert.That(PartyModelCache.RegisterForTest("c007", MakeSynth("c007")), Is.True); // Rikku: not met yet
                Assert.That(AeonModelCache.RegisterForTest("s001", MakeSynth("s001")), Is.True);
                Assert.That(AeonModelCache.RegisterForTest("s006", MakeSynth("s006")), Is.True); // Bahamut: not yet
                uint joined = ShowcasePicker.JoinedMask(SaveWithJoined(0, 8)); // Tidus and Valefor
                var picker = new ShowcasePicker(11);
                var seen = new HashSet<string>();
                for (int i = 0; i < 60; i++)
                {
                    if (picker.Peek(library, new ShowcaseMemory(), joined) is not { } pick) break;
                    seen.Add(pick.Model);
                    picker.Commit(pick);
                }
                Assert.That(seen, Is.EquivalentTo(new[] { "c001", "s001" }), "only the joined member and aeon are drawn");

                // nobody joined (a save not read yet): no party member or aeon at all
                Assert.That(new ShowcasePicker(3).Peek(library, new ShowcaseMemory(), 0u), Is.Null);
            }
            finally
            {
                AeonModelCache.ResetForTests();
                PartyModelCache.ResetForTests();
            }
        }

        [Test]
        public void ALoneResidentModelIsShownAgainRatherThanNothing()
        {
            // one held weapon, nothing else resident: the second screen in a row turns it again (before the review it
            // had no model at all, the no-repeat rule leaving the draw empty)
            var memory = new ShowcaseMemory();
            memory.Note(new[] { new Actor { Slot = 0, Model = "w041", Parent = 1 } }, _ => "");
            var library = LibraryWith("w041");
            var picker = new ShowcasePicker(5);
            for (int screen = 0; screen < 3; screen++)
            {
                var drawn = picker.Peek(library, memory);
                Assert.That(drawn.HasValue, Is.True, $"screen {screen} has a model");
                var p = drawn!.Value;
                Assert.That(p.Model, Is.EqualTo("w041"));
                picker.Commit(p);
            }
            // once a second model is resident, the no-repeat rule is back
            memory.Note(new[] { new Actor { Slot = 0, Model = "f002" } }, _ => "");
            var two = LibraryWith("w041", "f002");
            var next = picker.Peek(two, memory)!.Value;
            Assert.That(next.Model, Is.EqualTo("f002"), "with another model resident, the last one is not repeated");
        }

        [Test]
        public void TheIdlePreloadTickAllocatesNothing()
        {
            // StateView3D ticks both caches on every frame of the session, long after their preloads end
            for (int i = 0; i < 4; i++) { AeonModelCache.TickPreload(null, null, ""); PartyModelCache.TickPreload(null, null, ""); }
            int allocs = Allocations.Least(() =>
            {
                for (int i = 0; i < 200; i++)
                {
                    AeonModelCache.TickPreload(null, null, "");
                    PartyModelCache.TickPreload(null, null, "");
                }
            });
            Assert.That(allocs, Is.EqualTo(0), "the preload's per-frame tick allocates nothing");
        }

        [Test]
        public void ASmallMachineKeepsThePreloadOff()
        {
            var big = new ResidentModelCache(new[] { "c001" }, "test-preload", "test-preload", "test stage", minSystemMemoryMb: 1);
            var small = new ResidentModelCache(new[] { "c001" }, "test-preload", "test-preload", "test stage", minSystemMemoryMb: int.MaxValue);
            var any = new ResidentModelCache(new[] { "c001" }, "test-preload", "test-preload", "test stage");
            Assert.That(big.Disabled, Is.False, "enough memory: on");
            Assert.That(small.Disabled, Is.True, "below the minimum: off");
            Assert.That(small.LowMemory, Is.True);
            Assert.That(any.Disabled, Is.False, "no minimum (the aeons): on");
            Assert.That(PartyModelCache.MinSystemMemoryMb, Is.GreaterThan(0), "the party's preload has a minimum");
        }

        [OneTimeTearDown]
        public void DestroySynthMesh()
        {
            if (SynthMesh != null) UnityEngine.Object.DestroyImmediate(SynthMesh);
        }
    }
}
