// FFXU (lane B624, mp-duel-camera): each player of a duel sees it from behind the own team, with everybody in the picture.
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Tests.EditMode
{
    public sealed class DuelFramingTests
    {
        // the places of the owner's reports of 2027-01-01 (field space): Yuna, Lulu and Rikku against Tidus, Auron and Wakka
        private static readonly byte[] A = { 1, 5, 6 }, B = { 0, 2, 4 };
        private static readonly Dictionary<int, Vector3> Home = new()
        {
            [1] = new Vector3(30.44f, 0, -7.28f), [5] = new Vector3(.06f, 0, -28.05f), [6] = new Vector3(-26.11f, 0, -31.45f),
            [0] = new Vector3(-16.97f, 0, 47.97f), [2] = new Vector3(39.58f, 0, 72.14f), [4] = new Vector3(13.41f, 0, 68.73f),
        };
        private const float Frame = 1f / 60;

        private GameObject _go = null!;
        private Camera _camera = null!;

        [SetUp]
        public void SetUp()
        {
            DuelFraming.Reset();
            _go = new GameObject("duel camera");
            _camera = _go.AddComponent<Camera>();
            _camera.aspect = 16f / 9;
            Viewport.Update(16f / 9, false);
            GameCamera();
        }

        [TearDown]
        public void TearDown()
        {
            DuelFraming.Reset();
            BattleData.Shared.View.ActingActor = BattleView.NoActor;
            Object.DestroyImmediate(_go);
        }

        /// <summary>The game's own shot, as <see cref="StateView3D"/> sets it each frame (the reports': behind team A).</summary>
        private void GameCamera()
        {
            _camera.transform.SetPositionAndRotation(new Vector3(-60.1f, 12.6f, -94.9f), Quaternion.Euler(-.4f, 38.2f, 0));
            _camera.fieldOfView = 22.6f;
            _camera.ResetProjectionMatrix();
        }

        private static Snapshot Battle()
        {
            var s = new Snapshot();
            s.World.Battle = true;
            foreach (var (index, at) in Home)
            {
                s.Battlers.Add(new Battler { Index = (byte)index, Exists = true, Hp = 100, MaxHp = 100 });
                s.Actors.Add(new Actor { Slot = (ushort)index, Id = (ushort)(index + 1), Kind = 0, Model = "c00" + (index + 1), Position = at });
            }
            return s;
        }

        private static void Move(Snapshot s, int index, Vector3 to) => s.Actors.Find(a => a.Id == index + 1)!.Position = to;
        private static void Duel(int local) => BattleSides.StageForTest(new DuelSideSnapshot(DuelSideSnapshot.Mask(A), DuelSideSnapshot.Mask(B), local));

        private bool Draw(Snapshot s, bool gameMode = true, bool closeUp = false)
        {
            GameCamera();
            return DuelFraming.Apply(_camera, s, null, 1, Frame, gameMode, closeUp);
        }

        /// <summary>The least room between anybody, feet to head, and the picture's edge (0: at it, below: out of it).</summary>
        private float Room(Snapshot s)
        {
            float room = 1;
            foreach (var a in s.Actors)
                foreach (float up in new[] { 0f, 20f })
                {
                    var v = _camera.WorldToViewportPoint(GameStateView.FieldPoint(a.Position) + Vector3.up * up);
                    if (v.z <= 0) return -1;
                    room = Mathf.Min(room, Mathf.Min(Mathf.Min(v.x, 1 - v.x), Mathf.Min(v.y, 1 - v.y)));
                }
            return room;
        }

        private static Vector3 Middle(byte[] team)
        {
            var sum = Vector3.zero;
            foreach (byte c in team) sum += GameStateView.FieldPoint(Home[c]);
            return sum / team.Length;
        }

        [TestCase(BattleSides.TeamA)]
        [TestCase(BattleSides.TeamB)]
        [TestCase(BattleSides.NoTeam)]
        public void TheCameraStandsBehindTheViewersTeamAndLooksAtTheOther(int local)
        {
            Duel(local);
            var s = Battle();
            Assert.That(Draw(s), Is.True);
            bool b = local == BattleSides.TeamB; // who only watches sees it as team A does
            Vector3 mine = Middle(b ? B : A), theirs = Middle(b ? A : B), ahead = (theirs - mine).normalized;
            var eye = _camera.transform.position;
            Assert.That(Vector3.Dot(eye - mine, ahead), Is.LessThan(-20), "behind the own team");
            Assert.That(Vector3.Dot(_camera.transform.forward, ahead), Is.GreaterThan(.75f), "looking at the other"); // (the game's own shot is 31 degrees off that line)
            Assert.That(eye.y, Is.GreaterThan(5));
            foreach (byte m in b ? B : A)
                foreach (byte t in b ? A : B)
                    Assert.That(Depth(m), Is.LessThan(Depth(t)), $"{m} stands before {t}");
            Assert.That(Room(s), Is.GreaterThan(.08f));
        }

        [TestCase(BattleSides.TeamA)]
        [TestCase(BattleSides.TeamB)]
        public void NobodyStandsBeforeAnybody(int local)
        {
            // live, 24 degrees aside: Kimahri stood before Yuna, and her KO was not seen
            Duel(local);
            Draw(Battle());
            foreach (var (i, a) in Home)
                foreach (var (j, b) in Home)
                {
                    if (i >= j) continue;
                    var (feet, head) = (View(a), View(a + Vector3.down * 21)); // (the field's y points down)
                    var (feet2, head2) = (View(b), View(b + Vector3.down * 21));
                    float tall = Mathf.Max(head.y - feet.y, head2.y - feet2.y);
                    Assert.That(Mathf.Abs(feet.x - feet2.x) * 16 / 9, Is.GreaterThan(tall * .45f), $"{i} and {j}");
                }
            Vector3 View(Vector3 field) => _camera.WorldToViewportPoint(GameStateView.FieldPoint(field));
        }

        private float Depth(int index) => _camera.WorldToViewportPoint(GameStateView.FieldPoint(Home[index])).z;

        [Test]
        public void BothPlayersSeeTheSamePictureOfTheirOwnSide()
        {
            var s = Battle();
            Duel(BattleSides.TeamA); Draw(s);
            var a = _camera.WorldToViewportPoint(GameStateView.FieldPoint(Home[1]));
            DuelFraming.Reset();
            Duel(BattleSides.TeamB); Draw(s);
            var b = _camera.WorldToViewportPoint(GameStateView.FieldPoint(Home[0])); // (who stands where Yuna does, on the other side)
            Assert.That((a - b).magnitude, Is.LessThan(.05f));
        }

        [TestCase(BattleSides.TeamA)]
        [TestCase(BattleSides.TeamB)]
        public void NobodyLeavesThePictureInAnyFrameOfAnAttackAndAKo(int local)
        {
            Duel(local);
            var s = Battle();
            s.Menus.BattleWindow = 1; // the first turn: the view is settled
            Draw(s);
            // Rikku runs to Tidus in half a second (the report of 19:07), and he is thrown 90 units sideways in another half
            Vector3 from = Home[6], to = new(-20.14f, 0, 30), fall = new(-105, 0, 60);
            var last = _camera.transform.position;
            float step = 0;
            for (int i = 1; i <= 30; i++) Next(6, Vector3.Lerp(from, to, i / 30f));
            for (int i = 1; i <= 30; i++) Next(0, Vector3.Lerp(Home[0], fall, i / 30f));
            s.Battlers.Find(b => b.Index == 0)!.Dead = true;
            for (int i = 0; i < 120; i++) Next(0, fall);
            Assert.That(Room(s), Is.GreaterThan(.1f), "and he lies well inside it, in the same turn");
            Assert.That(step, Is.LessThan(8), "without a jump");

            void Next(int who, Vector3 at)
            {
                Move(s, who, at);
                Assert.That(Draw(s), Is.True);
                Assert.That(Room(s), Is.GreaterThan(.03f), $"{who} at {at}");
                step = Mathf.Max(step, (_camera.transform.position - last).magnitude);
                last = _camera.transform.position;
            }
        }

        [Test]
        public void TheViewDoesNotTurnWithWhoRunsAndComesBackAfterwards()
        {
            Duel(BattleSides.TeamA);
            var s = Battle();
            s.Menus.BattleWindow = 1;
            Draw(s);
            var turn = _camera.transform.rotation;
            var eye = _camera.transform.position;
            Move(s, 5, new Vector3(90, 0, 110));
            for (int i = 0; i < 60; i++) Draw(s);
            Assert.That(Quaternion.Angle(turn, _camera.transform.rotation), Is.LessThan(.01f));
            Assert.That((eye - _camera.transform.position).magnitude, Is.GreaterThan(5));
            Move(s, 5, Home[5]);
            for (int i = 0; i < 600; i++) Draw(s);
            Assert.That((eye - _camera.transform.position).magnitude, Is.LessThan(.5f));
        }

        [Test]
        public void WhoIsThrownOutOfTheFieldDoesNotTakeTheCameraAlong()
        {
            Duel(BattleSides.TeamA);
            var s = Battle();
            s.Menus.BattleWindow = 1;
            Draw(s);
            Move(s, 0, new Vector3(-5000, 0, 5000));
            for (int i = 0; i < 300; i++) Draw(s);
            Assert.That(_camera.transform.position.magnitude, Is.LessThan(600));
        }

        [Test]
        public void AnyOtherBattleAndAnyOtherCameraAreLeftAlone()
        {
            var s = Battle();
            GameCamera();
            var (eye, turn, projection) = (_camera.transform.position, _camera.transform.rotation, _camera.projectionMatrix);
            void Untouched(string why)
            {
                Assert.That(DuelFraming.Active, Is.False, why);
                Assert.That(_camera.transform.position, Is.EqualTo(eye), why);
                Assert.That(_camera.transform.rotation, Is.EqualTo(turn), why);
                Assert.That(_camera.projectionMatrix, Is.EqualTo(projection), why);
            }
            Assert.That(Draw(s), Is.False); Untouched("an ordinary battle");
            Duel(BattleSides.TeamB);
            Assert.That(Draw(s), Is.True); Assert.That(DuelFraming.Active, Is.True);
            Assert.That(Draw(s, gameMode: false), Is.False); Untouched("the free camera");
            Assert.That(Draw(s), Is.True, "and back from it");
            Assert.That(Draw(s, closeUp: true), Is.False); Untouched("a check's close-up");
            s.World.Battle = false;
            Assert.That(Draw(s), Is.False); Untouched("the field");
        }

        [Test]
        public void TheSnapshotIsOnlyRead()
        {
            Duel(BattleSides.TeamB);
            var s = Battle();
            for (int i = 0; i < 10; i++) Draw(s);
            foreach (var a in s.Actors) Assert.That(a.Position, Is.EqualTo(Home[a.Id - 1]));
            foreach (var b in s.Battlers) Assert.That((b.Hp, b.Dead, b.Ctb), Is.EqualTo((100, false, new Battler().Ctb)));
        }

        [Test]
        public void ARevivingFighterIsFramedWhereTheBodyIsDrawnNotAtTheEmptyHomeSlot()
        {
            Duel(BattleSides.TeamA);
            var s = Battle();
            s.Menus.BattleWindow = 1;
            Assert.That(Draw(s), Is.True);
            var home = GameStateView.FieldPoint(Home[0]);
            var mid = Vector3.zero;
            foreach (var at in Home.Values) mid += GameStateView.FieldPoint(at);
            mid /= Home.Count;
            // beside the field, far enough to leave this shot, still close enough that the camera follows
            Vector3 lie = mid;
            bool left = false;
            for (float d = 50; d <= 120 && !left; d += 10)
            {
                var tryAt = mid + _camera.transform.right * d;
                if (!InPicture(_camera.WorldToViewportPoint(tryAt))) { lie = tryAt; left = true; }
            }
            Assert.That(left, Is.True, "a place beside the field starts outside the settled shot");

            var body = new RagdollBody { Battler = 0, Returning = true, LiePoint = lie, Progress = 0 };
            body.Over.RootPosition = home; // Return has not run: the stale home place must not be framed
            Assert.That(DuelFraming.ReturnPlace(body), Is.EqualTo(lie));
            DuelFraming.BodiesForTest = new[] { body };
            for (int i = 0; i < 90; i++) Assert.That(Draw(s), Is.True);
            Assert.That(InPicture(_camera.WorldToViewportPoint(lie)), Is.True, "the get-up is in the picture");
            Assert.That(InPicture(_camera.WorldToViewportPoint(home)), Is.True, "the others at home stay in it");

            var run = Vector3.Lerp(home, lie, .45f);
            body.Progress = .6f;
            body.Over.RootPosition = run;
            Assert.That(DuelFraming.ReturnPlace(body), Is.EqualTo(run));
            for (int i = 0; i < 90; i++) Assert.That(Draw(s), Is.True);
            Assert.That(InPicture(_camera.WorldToViewportPoint(run)), Is.True, "the run back is followed once Return has written it");
        }

        private static bool InPicture(Vector3 viewport) =>
            viewport.z > 0 && viewport.x is > .04f and < .96f && viewport.y is > .04f and < .96f;

        [Test]
        public void AScriptedShotIsLeftToTheGameAndIdleFramingResumes()
        {
            Duel(BattleSides.TeamA);
            var s = Battle();
            s.Menus.BattleWindow = 1;
            Assert.That(Draw(s), Is.True);
            var cameras = new BattleCameras { Valid = true, InBattle = true, Showing = 0, Moving = false };
            DuelFraming.CamerasForTest = cameras;
            BattleData.Shared.View.ActingActor = 1;

            cameras.Moving = true;
            GameCamera();
            var game = (_camera.transform.position, _camera.transform.rotation, _camera.projectionMatrix);
            Assert.That(DuelFraming.Apply(_camera, s, null, 1, Frame, true, false), Is.False);
            Untouched("a camera move (a spell, a summon)");
            cameras.Moving = false;
            cameras.Showing = -1;
            GameCamera();
            Assert.That(DuelFraming.Apply(_camera, s, null, 1, Frame, true, false), Is.False);
            Untouched("an action whose shot is not an idle one");

            cameras.Showing = 0;
            Assert.That(Draw(s), Is.True, "idle framing resumes, and an attack that does not take the camera stays in it");
            Assert.That(DuelFraming.Active, Is.True);
            Assert.That(_camera.transform.position, Is.Not.EqualTo(game.position));

            cameras.Showing = -1;
            BattleData.Shared.View.ActingActor = BattleView.NoActor;
            Assert.That(Draw(s), Is.True, "a shot not learned yet, with nobody acting, is not a scripted camera");

            void Untouched(string why)
            {
                Assert.That(DuelFraming.Active, Is.False, why);
                Assert.That(_camera.transform.position, Is.EqualTo(game.position), why);
                Assert.That(_camera.transform.rotation, Is.EqualTo(game.rotation), why);
                Assert.That(_camera.projectionMatrix, Is.EqualTo(game.projectionMatrix), why);
            }
        }

        [Test]
        public void TheEffectsAreNotSwitchedForIt()
        {
            // the bypass lets effect programs run that draw random numbers: a duel's two games must run the same ones
            Duel(BattleSides.TeamB);
            Draw(Battle());
            Assert.That(DuelFraming.Active, Is.True);
            Assert.That(KoFraming.Adjusting, Is.False);
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Game, false, KoFraming.Adjusting), Is.False);
        }
    }
}
