#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B108: shared actor/weapon group helper (holder + held weapons/props, multi-hop chains, hidden/disabled
    /// skipping, monsters without weapons), battle weapon-box picking, draw queue merging, and CTB avatar framing
    /// immunity to long weapons.
    /// </summary>
    public sealed class WeaponGroupTests
    {
        private readonly List<Object> _created = new();
        private bool _savedDisabled;
        private bool _savedOffscreenFreeze;
        private bool _savedLegacyMidpoint;

        [SetUp]
        public void SetUp()
        {
            _savedDisabled = ActorGroup.Disabled;
            _savedOffscreenFreeze = BattlePortraits.OffscreenFreeze;
            _savedLegacyMidpoint = PortraitFraming.LegacyMidpoint;
            ActorGroup.Disabled = false;
            BattlePortraits.OffscreenFreeze = false;
            PortraitFraming.LegacyMidpoint = false;
        }

        [TearDown]
        public void TearDown()
        {
            ActorGroup.Disabled = _savedDisabled;
            BattlePortraits.OffscreenFreeze = _savedOffscreenFreeze;
            PortraitFraming.LegacyMidpoint = _savedLegacyMidpoint;
            for (int i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            _created.Clear();
        }

        private static Actor MakeActor(ushort slot, short parent = -1, byte kind = 0, string model = "c001") =>
            new Actor { Slot = slot, Parent = parent, Kind = kind, Model = model };

        private MeshRenderer MakeBoxRenderer(string name, Vector3 center, Vector3 size, bool enabled = true, bool active = true)
        {
            var go = new GameObject(name);
            _created.Add(go);
            var mesh = new Mesh { name = name + "_mesh" };
            _created.Add(mesh);
            Vector3 h = size * 0.5f;
            mesh.vertices = new[]
            {
                center + new Vector3(-h.x, -h.y, -h.z),
                center + new Vector3( h.x, -h.y, -h.z),
                center + new Vector3( h.x,  h.y, -h.z),
                center + new Vector3(-h.x,  h.y, -h.z),
                center + new Vector3(-h.x, -h.y,  h.z),
                center + new Vector3( h.x, -h.y,  h.z),
                center + new Vector3( h.x,  h.y,  h.z),
                center + new Vector3(-h.x,  h.y,  h.z),
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7 };
            mesh.RecalculateBounds();
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.enabled = enabled;
            go.SetActive(active);
            return mr;
        }

        [Test]
        public void GroupHelper_HolderWithOneWeapon_CollectsBothRenderers()
        {
            var actors = new List<Actor>
            {
                MakeActor(1, -1, 0, "c001"),
                MakeActor(5, 1, 4, "w001"),
                MakeActor(2, -1, 0, "c002"),
                MakeActor(6, 2, 4, "w002"),
            };
            var body = MakeBoxRenderer("tidus", Vector3.zero, new Vector3(4, 18, 4));
            var sword = MakeBoxRenderer("sword", new Vector3(4, 10, 0), new Vector3(1, 14, 1));
            var otherBody = MakeBoxRenderer("yuna", new Vector3(20, 0, 0), new Vector3(4, 17, 4));
            var staff = MakeBoxRenderer("staff", new Vector3(23, 10, 0), new Vector3(1, 20, 1));
            var bySlot = new Dictionary<ushort, IReadOnlyList<Renderer>>
            {
                [1] = new Renderer[] { body },
                [5] = new Renderer[] { sword },
                [2] = new Renderer[] { otherBody },
                [6] = new Renderer[] { staff },
            };

            var renderers = new List<Renderer>();
            var scratch = new List<ushort>();
            bool ok = ActorGroup.CollectRenderers(1, actors, renderers, scratch, s => bySlot.TryGetValue(s, out var r) ? r : null);

            Assert.That(ok, Is.True);
            Assert.That(renderers, Is.EqualTo(new Renderer[] { body, sword }));
            Assert.That(ActorGroup.HolderOf(actors, 5), Is.EqualTo(1));
            Assert.That(ActorGroup.IsHeld(actors, 5), Is.True);
            Assert.That(ActorGroup.IsHeld(actors, 1), Is.False);
        }

        [Test]
        public void GroupHelper_WeaponBoundToWeapon_FollowsParentChain()
        {
            // Holder #3 holds lance #10, and a tassel/ornament #14 is bound to lance #10.
            var actors = new List<Actor>
            {
                MakeActor(3, -1, 0, "c005"),
                MakeActor(10, 3, 4, "w050"),
                MakeActor(14, 10, 4, "w051"),
            };
            var body = MakeBoxRenderer("kimahri", Vector3.zero, new Vector3(6, 22, 6));
            var lance = MakeBoxRenderer("lance", new Vector3(5, 16, 0), new Vector3(1, 30, 1));
            var ornament = MakeBoxRenderer("ornament", new Vector3(5, 31, 0), new Vector3(2, 2, 2));
            var bySlot = new Dictionary<ushort, IReadOnlyList<Renderer>>
            {
                [3] = new Renderer[] { body },
                [10] = new Renderer[] { lance },
                [14] = new Renderer[] { ornament },
            };

            Assert.That(ActorGroup.HolderOf(actors, 10), Is.EqualTo(3));
            Assert.That(ActorGroup.HolderOf(actors, 14), Is.EqualTo(3));

            var renderers = new List<Renderer>();
            var scratch = new List<ushort>();
            bool ok = ActorGroup.CollectRenderers(3, actors, renderers, scratch, s => bySlot.TryGetValue(s, out var r) ? r : null);

            Assert.That(ok, Is.True);
            Assert.That(renderers, Is.EqualTo(new Renderer[] { body, lance, ornament }));
        }

        [Test]
        public void GroupHelper_HiddenOrDisabledWeapon_IsSkipped()
        {
            var actors = new List<Actor>
            {
                MakeActor(1, -1, 0, "c001"),
                MakeActor(5, 1, 4, "w001"), // inactive GameObject (hidden actor)
                MakeActor(6, 1, 4, "w002"), // disabled Renderer (hidden part)
                MakeActor(7, 1, 4, "w003"), // active & enabled
            };
            var body = MakeBoxRenderer("body", Vector3.zero, new Vector3(4, 18, 4), enabled: true, active: true);
            var hiddenGo = MakeBoxRenderer("hidden_go", Vector3.right * 4f, Vector3.one * 3f, enabled: true, active: false);
            var disabledPart = MakeBoxRenderer("disabled_part", Vector3.right * 5f, Vector3.one * 3f, enabled: false, active: true);
            var shownWeapon = MakeBoxRenderer("shown_weapon", Vector3.right * 6f, Vector3.one * 3f, enabled: true, active: true);
            var bySlot = new Dictionary<ushort, IReadOnlyList<Renderer>>
            {
                [1] = new Renderer[] { body },
                [5] = new Renderer[] { hiddenGo },
                [6] = new Renderer[] { disabledPart },
                [7] = new Renderer[] { shownWeapon },
            };

            var renderers = new List<Renderer>();
            var scratch = new List<ushort>();
            bool ok = ActorGroup.CollectRenderers(1, actors, renderers, scratch, s => bySlot.TryGetValue(s, out var r) ? r : null);

            Assert.That(ok, Is.True);
            Assert.That(renderers, Is.EqualTo(new Renderer[] { body, shownWeapon }));
        }

        [Test]
        public void GroupHelper_MonsterWithNoWeapon_ReturnsOnlyOwnRenderers()
        {
            var actors = new List<Actor>
            {
                MakeActor(1, -1, 0, "c001"),
                MakeActor(5, 1, 4, "w001"),
                MakeActor(20, -1, 1, "m001"),
            };
            var monster = MakeBoxRenderer("dingo", new Vector3(50, 0, 0), new Vector3(8, 12, 24));
            var bySlot = new Dictionary<ushort, IReadOnlyList<Renderer>>
            {
                [20] = new Renderer[] { monster },
            };

            var held = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 20, held);
            Assert.That(held, Is.Empty);

            var renderers = new List<Renderer>();
            var scratch = new List<ushort>();
            bool ok = ActorGroup.CollectRenderers(20, actors, renderers, scratch, s => bySlot.TryGetValue(s, out var r) ? r : null);
            Assert.That(ok, Is.True);
            Assert.That(renderers, Is.EqualTo(new Renderer[] { monster }));
        }

        [Test]
        public void GroupHelper_DisabledFlag_ReturnsSingleSlotOnly()
        {
            var actors = new List<Actor>
            {
                MakeActor(1, -1, 0, "c001"),
                MakeActor(5, 1, 4, "w001"),
            };
            var body = MakeBoxRenderer("body", Vector3.zero, new Vector3(4, 18, 4));
            var sword = MakeBoxRenderer("sword", new Vector3(4, 10, 0), new Vector3(1, 14, 1));
            var bySlot = new Dictionary<ushort, IReadOnlyList<Renderer>>
            {
                [1] = new Renderer[] { body },
                [5] = new Renderer[] { sword },
            };

            ActorGroup.Disabled = true;
            var renderers = new List<Renderer>();
            var scratch = new List<ushort>();
            bool ok = ActorGroup.CollectRenderers(1, actors, renderers, scratch, s => bySlot.TryGetValue(s, out var r) ? r : null);
            Assert.That(ok, Is.True);
            Assert.That(renderers, Is.EqualTo(new Renderer[] { body }));
        }

        [Test]
        public void BattleBodyPicking_HoveringWeaponBoxOutsideBodyPicksHolder()
        {
            // Party member 4 (Auron) body box + separate long sword box extending to the right; monster 20 behind.
            var bodies = new List<(int Actor, Rect Box)>
            {
                (4, new Rect(100, 100, 80, 160)),
                (20, new Rect(150, 80, 220, 220)),
            };
            var weapons = new List<(int Actor, Rect Box)>
            {
                (4, new Rect(175, 90, 60, 120)),
            };

            // Point on Auron's sword outside his body box (overlaps monster 20's larger box): sword box is tighter, picks Auron (4).
            int picked = BattleMenuView.BodyAtWithWeapons(bodies, weapons, new Vector2(210, 140), out _);
            Assert.That(picked, Is.EqualTo(4));

            // Point on monster 20 well away from Auron and his sword: picks monster 20.
            int pickedFoe = BattleMenuView.BodyAtWithWeapons(bodies, weapons, new Vector2(320, 140), out _);
            Assert.That(pickedFoe, Is.EqualTo(20));

            // Point in empty air above Auron's body (not inside inflated union AABB): picks nobody.
            int pickedAir = BattleMenuView.BodyAtWithWeapons(bodies, weapons, new Vector2(110, 85), out _);
            Assert.That(pickedAir, Is.EqualTo(-1));
        }

        [Test]
        public void AvatarFraming_LongWeaponDoesNotShrinkOrShiftTheFace()
        {
            // Character standing 20 units tall (feet at y=0, head at y=17..20), holding a 60-unit-long lance/greatsword
            // extending far above and sideways from the character.
            var bodyRenderer = MakeBoxRenderer("auron_body", new Vector3(0, 10, 0), new Vector3(6, 20, 4));
            var longWeaponRenderer = MakeBoxRenderer("auron_sword", new Vector3(14, 30, 0), new Vector3(24, 60, 4));

            var bodyParts = new List<ClassicLibrary.Part>
            {
                new ClassicLibrary.Part(bodyRenderer, bodyRenderer.GetComponent<MeshFilter>().sharedMesh, default, 0, 0),
            };
            var combinedParts = new List<ClassicLibrary.Part>
            {
                new ClassicLibrary.Part(bodyRenderer, bodyRenderer.GetComponent<MeshFilter>().sharedMesh, default, 0, 0),
                new ClassicLibrary.Part(longWeaponRenderer, longWeaponRenderer.GetComponent<MeshFilter>().sharedMesh, default, 0, 1),
            };

            // 1. Party ("person") framing reads bounds strictly from the character's own model parts, never the weapon.
            Assert.That(BattlePortraits.BodyBounds(bodyParts, out Bounds bodyBox), Is.True);
            Assert.That(BattlePortraits.BodyBounds(combinedParts, out Bounds naiveBox), Is.True);
            float bodyHeight = Mathf.Max(bodyBox.size.y, Mathf.Max(bodyBox.size.x, bodyBox.size.z));
            float naiveHeight = Mathf.Max(naiveBox.size.y, Mathf.Max(naiveBox.size.x, naiveBox.size.z));
            Assert.That(naiveHeight, Is.GreaterThan(bodyHeight * 2.5f), "sanity: a long weapon would more than double naive bounds");

            var headPos = new Vector3(0, 17.5f, 0);
            var crownPos = new Vector3(0, 20.0f, 0);
            BattlePortraits.PersonFrame(headPos, crownPos, bodyHeight, out Vector3 faceCentre, out float faceRadius);
            BattlePortraits.PersonFrame(headPos, crownPos, naiveHeight, out Vector3 naiveCentre, out float naiveRadius);

            // Body-only framing keeps the face tight (~3.8 units radius) and centered on head/crown, whereas including
            // the weapon in bounds would zoom out >2.5x and pull the center downward.
            Assert.That(faceRadius, Is.EqualTo(0.19f * 20f).Within(1e-3f));
            Assert.That(naiveRadius, Is.GreaterThan(faceRadius * 2.5f));
            Assert.That(Mathf.Abs(faceCentre.y - 18.75f), Is.LessThan(1f), "face stays centered on head/crown");
            Assert.That(faceCentre.y, Is.GreaterThan(naiveCentre.y + 1f), "long weapon would shift centre down if included in framing");

            // 2. Humanoid framing (e.g. Kimahri as a foe m112) runs on body points only (held weapons are separate actors),
            // and lane B353's outlier-robust core also ensures a thin protruding lance/prop attached to the model itself
            // cannot zoom out or pull the face frame even though naive raw bounds would more than double.
            var bodyPts = new List<Vector3>();
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 8; y++)
                    for (int z = 0; z < 4; z++)
                        bodyPts.Add(new Vector3(-3f + x * 2f, y * (20f / 7f), -2f + z * (4f / 3f)));
            var bodyArr = bodyPts.ToArray();
            var head = new Vector3(0, 18.5f, 0);
            var dir = Vector3.forward;

            Assert.That(PortraitFraming.Classify(PortraitFraming.Measure(bodyArr, bodyArr.Length, head)), Is.EqualTo(PortraitMode.Humanoid));
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, bodyArr, bodyArr.Length, head, dir, out var fitCentre, out float fitRadius), Is.True);
            // A long lance/greatsword held right beside the shoulder (within Humanoid's lateral band, extending high above the head)
            var withWeapon = new List<Vector3>(bodyPts);
            for (int k = 0; k < 20; k++)
                withWeapon.Add(new Vector3(5f + k * 0.1f, 14f + k * 2.2f, 0));
            var withWeaponArr = withWeapon.ToArray();
            float rawBodyY = 20f, rawWeaponY = 14f + 19 * 2.2f;
            Assert.That(rawWeaponY, Is.GreaterThan(rawBodyY * 2.5f), "sanity: the protruding lance more than doubles raw bounds");
            Assert.That(PortraitFraming.Fit(PortraitMode.Humanoid, withWeaponArr, withWeaponArr.Length, head, dir, out var weaponCentre, out float weaponRadius), Is.True);

            Assert.That(fitRadius, Is.LessThan(10f), "body-only Humanoid framing stays tight on head and shoulders");
            Assert.That(weaponRadius, Is.EqualTo(fitRadius).Within(fitRadius * 0.2f), "lane B353: attached protruding weapon must not zoom out Humanoid framing");
            Assert.That(Vector3.Distance(weaponCentre, fitCentre), Is.LessThan(fitRadius * 0.25f), "lane B353: attached protruding weapon must not shift Humanoid framing");
        }

        [Test]
        public void AvatarDraws_WeaponAndBodySortOpaqueBeforeBlendedGlass()
        {
            var shader = Shader.Find("Hidden/InternalErrorShader");
            var opaqueMat = new Material(shader) { renderQueue = 2000 };
            var glassMat = new Material(shader) { renderQueue = 3100 };
            _created.Add(opaqueMat);
            _created.Add(glassMat);

            var rBody = MakeBoxRenderer("body", Vector3.zero, Vector3.one);
            var rGoggles = MakeBoxRenderer("goggles", Vector3.zero, Vector3.one);
            var rWeaponOpaque = MakeBoxRenderer("weapon_blade", Vector3.right, Vector3.one);
            var rWeaponGlow = MakeBoxRenderer("weapon_glow", Vector3.right, Vector3.one);

            var merged = new List<BattlePortraits.Draw>
            {
                new BattlePortraits.Draw { Renderer = rBody, Material = opaqueMat, Queue = 2000 },
                new BattlePortraits.Draw { Renderer = rGoggles, Material = glassMat, Queue = 3100 },
                new BattlePortraits.Draw { Renderer = rWeaponOpaque, Material = opaqueMat, Queue = 2000 },
                new BattlePortraits.Draw { Renderer = rWeaponGlow, Material = glassMat, Queue = 3100 },
            };

            BattlePortraits.SortDrawsByQueue(merged);

            Assert.That(merged[0].Renderer, Is.SameAs(rBody));
            Assert.That(merged[1].Renderer, Is.SameAs(rWeaponOpaque));
            Assert.That(merged[2].Renderer, Is.SameAs(rGoggles));
            Assert.That(merged[3].Renderer, Is.SameAs(rWeaponGlow));
        }

        private static Vector2 ProjectSeen(Vector3 p, Vector3 centre, float radius, Vector3 direction)
        {
            float tan = Mathf.Tan(PortraitFraming.Fov * .5f * Mathf.Deg2Rad);
            var d = direction.normalized;
            var eye = centre + d * (radius / tan);
            var right = Vector3.Cross(Vector3.up, d).normalized;
            var up = Vector3.Cross(d, right);
            float z = Vector3.Dot(eye - p, d);
            var q = p - eye;
            return new Vector2(Vector3.Dot(q, right), Vector3.Dot(q, up)) / (z * tan);
        }

        [Test]
        public void MidpointFraming_RoundBossKeepsTopMarginAndDoesNotFillDisc()
        {
            // Sinspawn Geneaux closed: broad round dome (65 wide x 54 high x 65 deep) sampled on a hemisphere/ellipsoid.
            var closed = new List<Vector3>();
            for (int iy = 0; iy < 8; iy++)
            {
                float t = iy / 7f; // 0..1
                float y = t * 54f;
                float r = 32f * Mathf.Sqrt(Mathf.Max(0.04f, 1f - t * t * 0.92f));
                for (int ia = 0; ia < 16; ia++)
                {
                    float a = ia * (2f * Mathf.PI / 16f);
                    closed.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                }
            }
            var pts = closed.ToArray();
            var head = new Vector3(0, 41f, 10f);
            var dir = new Vector3(0.4f, 0.14f, 0.9f).normalized;

            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, pts, pts.Length, head, dir, out var centre, out float radius), Is.True);
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < pts.Length; i++)
            {
                var s = ProjectSeen(pts[i], centre, radius, dir);
                if (s.y < minY) minY = s.y;
                if (s.y > maxY) maxY = s.y;
            }

            // Body fills at most ~86% of the avatar's height (2.0 total NDC span -> <= 1.72) and leaves clear top headroom
            // above the dome so the outline and backdrop are visible at the top.
            float heightFill = (maxY - minY) * 0.5f;
            Assert.That(heightFill, Is.LessThanOrEqualTo(0.88f), $"closed round boss height fill {heightFill:F3} too large");
            Assert.That(maxY, Is.LessThanOrEqualTo(0.88f), $"closed round boss top {maxY:F3} leaves no top margin");

            // Contrast against LegacyMidpoint: old middle-80% framing zoomed past the dome top (maxY > 0.98).
            PortraitFraming.LegacyMidpoint = true;
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, pts, pts.Length, head, dir, out var oldCentre, out float oldRadius), Is.True);
            float oldMaxY = float.NegativeInfinity;
            for (int i = 0; i < pts.Length; i++)
            {
                var s = ProjectSeen(pts[i], oldCentre, oldRadius, dir);
                if (s.y > oldMaxY) oldMaxY = s.y;
            }
            Assert.That(oldMaxY, Is.GreaterThan(0.98f), "sanity: legacy midpoint cropped the closed dome");
            Assert.That(radius, Is.GreaterThan(oldRadius), "new framing zooms out enough to show the dome silhouette");
        }

        [Test]
        public void OffscreenPortrait_CameraCulledBattlerStaysVisibleWhileRealHideStaysHidden()
        {
            var identityWorld = new float[16];
            identityWorld[0] = identityWorld[5] = identityWorld[10] = identityWorld[15] = 1f;
            var bones = new List<Bone> { new Bone() };

            // Normally drawn battler
            var drawn = new Actor { Slot = 20, Id = 0x1001, Drawn = true, Hidden = 0, Alpha = 1f, World = identityWorld, Bones = bones };
            Assert.That(BattlePortraits.PortraitVisible(drawn, 0), Is.True);

            // Culled ONLY by the game camera (Hidden=0x08 frustum bit, F_CLIP=0x800 set, Drawn=false, Alpha=1, bones live)
            var culled = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = 0x08, Alpha = 1f,
                Flags = GameStateView.CullApplies, World = identityWorld, Bones = bones,
            };
            Assert.That(BattlePortraits.PortraitVisible(culled, 0), Is.True, "camera-culled enemy must keep animating");

            // With OffscreenFreeze (legacy behavior), camera-culled enemy freezes
            BattlePortraits.OffscreenFreeze = true;
            Assert.That(BattlePortraits.PortraitVisible(culled, 0), Is.False);
            BattlePortraits.OffscreenFreeze = false;

            // Battle camera hides (MsSetChrVisibleCamera -> HIDE_BATTLE|HIDE_EFFECT = 0x12, F_CLIP off in battle)
            // keep live bones in Ch_CalcMain, so CTB avatars keep animating while the actor stays off the main camera.
            var hiddenByBattleCamera = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f,
                Flags = 0, World = identityWorld, Bones = bones,
            };
            Assert.That(BattlePortraits.PortraitVisible(hiddenByBattleCamera, 0), Is.True, "MsSetChrVisibleCamera (0x12) must keep animating");
            BattlePortraits.OffscreenFreeze = true;
            Assert.That(BattlePortraits.PortraitVisible(hiddenByBattleCamera, 0), Is.False, "OffscreenFreeze reproduces battle-camera freeze");
            BattlePortraits.OffscreenFreeze = false;

            // Real event hides (HIDE_EVENT=0x01), Alpha=0, Purged=0x20, or unloaded bones must stay hidden
            var hiddenEvent = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = 0x01, Alpha = 1f,
                Flags = GameStateView.CullApplies, World = identityWorld, Bones = bones,
            };
            var hiddenEventAndBattle = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = 0x13, Alpha = 1f,
                Flags = 0, World = identityWorld, Bones = bones,
            };
            var hiddenAlpha = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = 0x12, Alpha = 0f,
                Flags = 0, World = identityWorld, Bones = bones,
            };
            var purged = new Actor
            {
                Slot = 20, Id = 0x1001, Drawn = false, Hidden = 0x12, Alpha = 1f,
                Flags2 = 0x20, World = identityWorld, Bones = bones,
            };
            Assert.That(BattlePortraits.PortraitVisible(hiddenEvent, 0), Is.False, "HIDE_EVENT must stay hidden");
            Assert.That(BattlePortraits.PortraitVisible(hiddenEventAndBattle, 0), Is.False, "HIDE_EVENT|HIDE_BATTLE must stay hidden");
            Assert.That(BattlePortraits.PortraitVisible(hiddenAlpha, 0), Is.False, "Alpha=0 must stay hidden");
            Assert.That(BattlePortraits.PortraitVisible(purged, 0), Is.False, "Purged model must stay hidden");
        }

        [Test]
        public void MidpointFraming_GeneauxOpenAndClosedStayFramedWithoutJump()
        {
            var closed = new List<Vector3>();
            var open = new List<Vector3>();
            for (int iy = 0; iy < 8; iy++)
            {
                float t = iy / 7f;
                float y = t * 54f;
                float r = 32f * Mathf.Sqrt(Mathf.Max(0.04f, 1f - t * t * 0.92f));
                for (int ia = 0; ia < 16; ia++)
                {
                    float a = ia * (2f * Mathf.PI / 16f);
                    var p = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                    closed.Add(p);
                    // Open form: shell petals flare slightly upward & outward at the top (+6 height, +4 radius)
                    float flare = t > 0.5f ? (t - 0.5f) * 2f : 0f;
                    open.Add(new Vector3(Mathf.Cos(a) * (r + 4f * flare), y + 6f * flare, Mathf.Sin(a) * (r + 4f * flare)));
                }
            }
            var dir = new Vector3(0.4f, 0.14f, 0.9f).normalized;
            var head = new Vector3(0, 41f, 10f);

            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, closed.ToArray(), closed.Count, head, dir, out var cClosed, out float rClosed), Is.True);
            Assert.That(PortraitFraming.Fit(PortraitMode.Midpoint, open.ToArray(), open.Count, head, dir, out var cOpen, out float rOpen), Is.True);

            float maxYOpen = float.NegativeInfinity;
            for (int i = 0; i < open.Count; i++)
            {
                var s = ProjectSeen(open[i], cOpen, rOpen, dir);
                if (s.y > maxYOpen) maxYOpen = s.y;
            }
            Assert.That(maxYOpen, Is.LessThanOrEqualTo(0.88f), $"open Geneaux top {maxYOpen:F3} leaves no top margin");
            // Framing must stay stable between closed and open (no dramatic zoom jump).
            float radiusRatio = rOpen / rClosed;
            Assert.That(radiusRatio, Is.InRange(0.90f, 1.25f), $"open/closed radius ratio {radiusRatio:F2} jumped too much");
            Assert.That(Vector3.Distance(cOpen, cClosed), Is.LessThan(0.25f * rClosed), "open/closed centre jumped too far");
        }

        [Test]
        public void CollectPortraitSlots_DoesNotUnhideHiddenWeaponWhenHolderIsDrawn()
        {
            var identityWorld = new float[16];
            identityWorld[0] = identityWorld[5] = identityWorld[10] = identityWorld[15] = 1f;
            var bones = new List<Bone> { new Bone() };

            // Wakka (slot 4, Drawn=true) throwing his Blitzball (slot 14, Parent=4, Hidden=0x12, Drawn=false)
            // plus Kimahri (slot 3, HiddenByBattleCamera=true) holding lance (slot 13, Parent=3, Hidden=0x12).
            var snap = new Snapshot
            {
                Actors = new List<Actor>
                {
                    new Actor { Slot = 4, Id = 0x0005, Parent = -1, Drawn = true, Hidden = 0, Alpha = 1f, World = identityWorld, Bones = bones },
                    new Actor { Slot = 14, Id = 0x4021, Parent = 4, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
                    new Actor { Slot = 3, Id = 0x0004, Parent = -1, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
                    new Actor { Slot = 13, Id = 0x4011, Parent = 3, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
                }
            };
            var view = new BattleView();
            view.Battlers[0] = new BattlerInfo { Index = 4, Slot = 4, Flags = 0x11 }; // InOrder | Shown
            view.Battlers[1] = new BattlerInfo { Index = 3, Slot = 3, Flags = 0x11 };
            view.BattlerCount = 2;

            var slots = new List<ushort>();
            BattlePortraits.CollectPortraitSlots(snap, view, new[] { 4, 3 }, slots);

            Assert.That(slots.Contains(4), Is.True);
            Assert.That(slots.Contains(14), Is.False, "hidden weapon on a drawn holder must NOT be unhidden onto HiddenLayer");
            Assert.That(slots.Contains(3), Is.True);
            Assert.That(slots.Contains(13), Is.True, "weapon held by a battle-camera-hidden holder must stay posed with its holder");
        }

        [Test]
        public void PortraitVisibleAndCollectSlots_ExcludesBenchFledDeadAndAllowsB92Minions()
        {
            var identityWorld = new float[16];
            identityWorld[0] = identityWorld[5] = identityWorld[10] = identityWorld[15] = 1f;
            var bones = new List<Bone> { new Bone() };

            Actor HiddenCameraActor(ushort slot, ushort id) => new Actor
            {
                Slot = slot, Id = id, Parent = -1, Drawn = false,
                Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones,
            };

            var minionActor = HiddenCameraActor(20, 0x1010);
            var benchedActor = HiddenCameraActor(5, 0x0006);
            var deadActor = HiddenCameraActor(2, 0x0003);
            var drawnPetrifiedActor = new Actor
            {
                Slot = 1, Id = 0x0002, Parent = -1, Drawn = true,
                Hidden = 0, Alpha = 1f, World = identityWorld, Bones = bones,
            };

            // B92 minion: Shown=false (+0xdd2 clear), InOrder=true (Flags=0x01)
            var minion = new BattlerInfo { Index = 20, Slot = 20, Flags = 0x01 };
            // Benched / fled / unspawned: InOrder=false, Dead=false
            var benched = new BattlerInfo { Index = 5, Slot = 5, Flags = 0x00 };
            // Dead: Dead=true, InOrder=false
            var dead = new BattlerInfo { Index = 2, Slot = 2, Flags = 0x02 };
            // Petrified on field: Drawn=true, InOrder=false
            var petrified = new BattlerInfo { Index = 1, Slot = 1, Flags = 0x30 };

            Assert.That(BattlePortraits.PortraitVisible(minion, minionActor, 0), Is.True, "camera-hidden B92 minion in CTB stays visible");
            Assert.That(BattlePortraits.PortraitVisible(benched, benchedActor, 0), Is.False, "benched/fled/unspawned battler must not pass HiddenByBattleCamera");
            Assert.That(BattlePortraits.PortraitVisible(dead, deadActor, 0), Is.False, "dead battler must not pass HiddenByBattleCamera");
            Assert.That(BattlePortraits.PortraitVisible(petrified, drawnPetrifiedActor, 0), Is.True, "drawn battler remains visible");

            var snap = new Snapshot { Actors = new List<Actor> { minionActor, benchedActor, deadActor, drawnPetrifiedActor } };
            var view = new BattleView { BattlerCount = 4 };
            view.Battlers[0] = minion;
            view.Battlers[1] = benched;
            view.Battlers[2] = dead;
            view.Battlers[3] = petrified;

            var slots = new List<ushort>();
            BattlePortraits.CollectPortraitSlots(snap, view, new[] { 20, 5, 2, 1 }, slots);

            Assert.That(slots, Is.EqualTo(new ushort[] { 20 }));
        }

        [Test]
        public void BattleGrouping_SeparateBattlerBoundViaParentIsNotSwallowedAndKeepsOwnWeapon()
        {
            // Boss body (slot 20) has Part B (slot 21) and grabbed Tidus (slot 1) bound to it via MsBindChrToChr
            // (Actor.Parent = 20); Tidus still holds his sword (slot 11, Parent = 1), and the boss holds a prop (slot 25, Parent = 20).
            var actors = new List<Actor>
            {
                MakeActor(20, -1, 1, "m090"),
                MakeActor(21, 20, 1, "m091"),
                MakeActor(1, 20, 0, "c001"),
                MakeActor(11, 1, 4, "w001"),
                MakeActor(25, 20, 4, "w099"),
            };
            var battle = new BattleView { InBattle = true, BattlerCount = 3 };
            battle.Battlers[0] = new BattlerInfo { Index = 20, Slot = 20, Flags = 0x11 };
            battle.Battlers[1] = new BattlerInfo { Index = 21, Slot = 21, Flags = 0x11 };
            battle.Battlers[2] = new BattlerInfo { Index = 0, Slot = 1, Flags = 0x11 };

            Assert.That(ActorGroup.HolderOf(actors, 21, battle), Is.EqualTo(21), "bound boss part stays its own root");
            Assert.That(ActorGroup.HolderOf(actors, 1, battle), Is.EqualTo(1), "grabbed party member stays its own root");
            Assert.That(ActorGroup.HolderOf(actors, 11, battle), Is.EqualTo(1), "grabbed party member keeps its weapon");
            Assert.That(ActorGroup.HolderOf(actors, 25, battle), Is.EqualTo(20), "boss keeps its own non-battler prop");

            var bossHeld = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 20, bossHeld, battle);
            Assert.That(bossHeld, Is.EqualTo(new ushort[] { 25 }));

            var tidusHeld = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 1, tidusHeld, battle);
            Assert.That(tidusHeld, Is.EqualTo(new ushort[] { 11 }));

            var partHeld = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 21, partHeld, battle);
            Assert.That(partHeld, Is.Empty);
        }

        [Test]
        public void GroupHelper_LassoCycleAndOutOfRangeParentAreSafe()
        {
            // Tail 10 -> 2 -> 3 -> 2 (lasso into cycle), and 4 -> 999 (missing/out-of-range parent).
            var actors = new List<Actor>
            {
                MakeActor(2, 3, 4, "w001"),
                MakeActor(3, 2, 4, "w002"),
                MakeActor(10, 2, 4, "w003"),
                MakeActor(4, 999, 4, "w004"),
                MakeActor(5, 4, 4, "w005"),
            };

            Assert.That(ActorGroup.HolderOf(actors, 2), Is.EqualTo(2));
            Assert.That(ActorGroup.HolderOf(actors, 3), Is.EqualTo(3));
            Assert.That(ActorGroup.HolderOf(actors, 10), Is.EqualTo(10));
            Assert.That(ActorGroup.HolderOf(actors, 4), Is.EqualTo(4));
            Assert.That(ActorGroup.HolderOf(actors, 5), Is.EqualTo(4));

            var heldBy2 = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 2, heldBy2);
            Assert.That(heldBy2, Is.Empty);
        }

        [Test]
        public void IsPortraitSlot_CameraCutAwayAndBackHasNoOneFrameWeaponBlink()
        {
            var identityWorld = new float[16];
            identityWorld[0] = identityWorld[5] = identityWorld[10] = identityWorld[15] = 1f;
            var bones = new List<Bone> { new Bone() };

            // Frame T: battle camera just cut away from Kimahri (slot 3) and his lance (slot 13); portraitSlots still
            // only holds {3} from frame T-1 when Kimahri was drawn. Lance must already resolve as portrait-only.
            var actorsCutAway = new List<Actor>
            {
                new Actor { Slot = 3, Id = 0x0004, Parent = -1, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
                new Actor { Slot = 13, Id = 0x4011, Parent = 3, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
            };
            var battle = new BattleView { InBattle = true, BattlerCount = 1 };
            battle.Battlers[0] = new BattlerInfo { Index = 3, Slot = 3, Flags = 0x11 };
            var portraitSlots = new HashSet<ushort> { 3 };

            Assert.That(StateView3D.IsPortraitSlot(3, -1, actorsCutAway, portraitSlots, battle), Is.True);
            Assert.That(StateView3D.IsPortraitSlot(13, 3, actorsCutAway, portraitSlots, battle), Is.True,
                "lance stays active on HiddenLayer on the exact frame camera cuts away, without waiting for Ui.LateUpdate");

            // Frame T+1: camera cuts back to Wakka (slot 4, now Drawn=true) while his Blitzball (slot 14) is hidden;
            // even if portraitSlots still contains {4, 14} from frame T, the thrown Blitzball must NOT stay portrait-only.
            var actorsCutBack = new List<Actor>
            {
                new Actor { Slot = 4, Id = 0x0005, Parent = -1, Drawn = true, Hidden = 0, Alpha = 1f, World = identityWorld, Bones = bones },
                new Actor { Slot = 14, Id = 0x4021, Parent = 4, Drawn = false, Hidden = GameStateView.BattleCameraHideBits, Alpha = 1f, World = identityWorld, Bones = bones },
            };
            var battleWakka = new BattleView { InBattle = true, BattlerCount = 1 };
            battleWakka.Battlers[0] = new BattlerInfo { Index = 4, Slot = 4, Flags = 0x11 };
            var staleSlots = new HashSet<ushort> { 4, 14 };

            Assert.That(StateView3D.IsPortraitSlot(14, 4, actorsCutBack, staleSlots, battleWakka), Is.False,
                "hidden weapon on a newly-drawn holder is deactivated immediately without a 1-frame HiddenLayer linger");
        }
    }
}
