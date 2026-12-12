#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ClickToMoveTests
    {
        // ---- synthetic grid walk-mesh builder (no game data) --------------------------------------------------------

        /// <summary>
        /// Builds a triangulated grid walk mesh in field space (cell size <paramref name="step"/>, y=0) where
        /// <paramref name="cellKind"/> returns the walk-mesh kind (0 open, 1 blocked, 14 player-blocked, -1 absent).
        /// Every adjacent pair of triangles gets exact reciprocal neighbour links.
        /// </summary>
        private static WalkMesh GridMesh(int cols, int rows, float step, System.Func<int, int, int> cellKind)
        {
            int vx = cols + 1, vz = rows + 1;
            var verts = new float[vx * vz * 3];
            for (int r = 0; r < vz; r++)
                for (int c = 0; c < vx; c++)
                {
                    int idx = (r * vx + c) * 3;
                    verts[idx] = c * step;
                    verts[idx + 1] = 0f;
                    verts[idx + 2] = r * step;
                }

            var tris = new List<int>();
            var cellTriA = new int[cols, rows];
            var cellTriB = new int[cols, rows];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int k = cellKind(c, r);
                    if (k < 0) { cellTriA[c, r] = cellTriB[c, r] = -1; continue; }
                    int v00 = r * vx + c;
                    int v10 = r * vx + (c + 1);
                    int v01 = (r + 1) * vx + c;
                    int v11 = (r + 1) * vx + (c + 1);
                    // Lower-right tri (v00, v10, v11) and upper-left tri (v00, v11, v01)
                    int ta = tris.Count / 7;
                    tris.Add(v00); tris.Add(v10); tris.Add(v11); tris.Add(-1); tris.Add(-1); tris.Add(-1); tris.Add(k);
                    int tb = tris.Count / 7;
                    tris.Add(v00); tris.Add(v11); tris.Add(v01); tris.Add(-1); tris.Add(-1); tris.Add(-1); tris.Add(k);
                    cellTriA[c, r] = ta;
                    cellTriB[c, r] = tb;
                }

            // Link shared edges automatically: edge k joins vertices k and (k+1)%3.
            int triCount = tris.Count / 7;
            var edges = new Dictionary<(int, int), (int Tri, int Edge)>();
            for (int t = 0; t < triCount; t++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int a = tris[t * 7 + k];
                    int b = tris[t * 7 + (k + 1) % 3];
                    var key = a < b ? (a, b) : (b, a);
                    if (edges.TryGetValue(key, out var other))
                    {
                        tris[t * 7 + 3 + k] = other.Tri;
                        tris[other.Tri * 7 + 3 + other.Edge] = t;
                    }
                    else
                    {
                        edges[key] = (t, k);
                    }
                }
            }

            return new WalkMesh { Vertices = verts, Triangles = tris.ToArray() };
        }

        private static bool SegmentCrossesBlocked(WalkMeshNav nav, Vector3 a, Vector3 b, int samples = 32)
        {
            for (int i = 1; i < samples; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / samples);
                for (int t = 0; t < nav.TriangleCount; t++)
                {
                    if (!nav.IsBlocked(t)) continue;
                    nav.GetTriangle(t, out Vector3 v0, out Vector3 v1, out Vector3 v2);
                    float s0 = WalkMeshNav.CrossXZ(v0, v1, p);
                    float s1 = WalkMeshNav.CrossXZ(v1, v2, p);
                    float s2 = WalkMeshNav.CrossXZ(v2, v0, p);
                    bool inside = (s0 > 1e-3f && s1 > 1e-3f && s2 > 1e-3f)
                        || (s0 < -1e-3f && s1 < -1e-3f && s2 < -1e-3f);
                    if (inside) return true;
                }
            }
            return false;
        }

        // ---- lane B167: switch kinds 0x30..0x3f through the game's kind map ------------------------------------------

        [Test]
        public void SwitchKindsBlockAsTheKindTheMapHolds()
        {
            var map = new uint[WalkMesh.SwitchKinds];
            // Without a map, or with the cleared map a room change leaves, a switch kind is open.
            Assert.That(WalkMesh.KindBlocksPlayer(0x30, null), Is.False);
            Assert.That(WalkMesh.KindBlocksPlayer(0x30, map), Is.False);
            // 1 and 14 keep the player out; 2 (all but the player) and 13 (chocobos) do not, as Sg_IdMatchChr has it.
            map[0] = 1; map[1] = 14; map[2] = 2; map[3] = 13;
            Assert.That(WalkMesh.KindBlocksPlayer(0x30, map), Is.True);
            Assert.That(WalkMesh.KindBlocksPlayer(0x31, map), Is.True);
            Assert.That(WalkMesh.KindBlocksPlayer(0x32, map), Is.False);
            Assert.That(WalkMesh.KindBlocksPlayer(0x33, map), Is.False);
            // A switch can stand for another switch (followed again), and a loop ends open, never hangs.
            map[4] = 0x30;
            Assert.That(WalkMesh.KindBlocksPlayer(0x34, map), Is.True);
            map[5] = 0x36; map[6] = 0x35;
            Assert.That(WalkMesh.KindBlocksPlayer(0x35, map), Is.False);
            // Plain kinds ignore the map.
            Assert.That(WalkMesh.KindBlocksPlayer(1, map), Is.True);
            Assert.That(WalkMesh.KindBlocksPlayer(0, map), Is.False);
            Assert.That(WalkMesh.KindBlocksPlayer(0x40, map), Is.False);
        }

        [Test]
        public void AClosedSwitchKindIsWalkedAroundAndAnOpenedOneAcross()
        {
            // A 3x3 room: the middle column's lower two cells are kind 48 (lchb13's dock switch); the top row is open.
            var mesh = GridMesh(3, 3, 10f, (c, r) => c == 1 && r < 2 ? 0x30 : 0);
            var nav = new WalkMeshNav(mesh);
            Assert.That(nav.SwitchTriangleCount, Is.EqualTo(4));
            var start = new Vector3(5f, 0f, 5f);
            var goal = new Vector3(25f, 0f, 5f);
            var way = new List<Vector3>();

            // The game's map is cleared: kind 48 is open and the path goes straight across.
            Assert.That(nav.FindPath(start, goal, way, cornerMargin: 0f), Is.True);
            Assert.That(way.Count, Is.EqualTo(1));

            // The script closes kind 48 (Native_4017_IdSetMapTable(48, 1)): the path goes round by the top row.
            var map = new uint[WalkMesh.SwitchKinds];
            map[0] = 1;
            Assert.That(nav.SetKindMap(map), Is.True);
            Assert.That(nav.SetKindMap(map), Is.False, "the same map again changes nothing");
            way.Clear();
            Assert.That(nav.FindPath(start, goal, way, cornerMargin: 0f), Is.True);
            Assert.That(way.Count, Is.GreaterThan(1));
            Assert.That(SegmentCrossesBlocked(nav, start, way[0]), Is.False);
            for (int i = 1; i < way.Count; i++)
                Assert.That(SegmentCrossesBlocked(nav, way[i - 1], way[i]), Is.False, $"leg {i} crosses the closed switch");
            float top = 0f;
            foreach (var p in way) top = Mathf.Max(top, p.z);
            Assert.That(top, Is.GreaterThanOrEqualTo(20f), "the detour runs through the open top row");

            // And opens it again: straight across once more.
            map[0] = 0;
            Assert.That(nav.SetKindMap(map), Is.True);
            way.Clear();
            Assert.That(nav.FindPath(start, goal, way, cornerMargin: 0f), Is.True);
            Assert.That(way.Count, Is.EqualTo(1));
        }

        // ---- pathing & funnel tests ---------------------------------------------------------------------------------

        [Test]
        public void CorridorPath_IsSingleStraightSegment()
        {
            var mesh = GridMesh(6, 1, 10f, (_, _) => 0);
            var nav = new WalkMeshNav(mesh);
            var way = new List<Vector3>();
            var start = new Vector3(3f, 0f, 5f);
            var goal = new Vector3(57f, 0f, 5f);

            Assert.That(nav.FindPath(start, goal, way), Is.True);
            Assert.That(way.Count, Is.EqualTo(1), "straight corridor should string-pull to one segment, not edge middles");
            Assert.That(Vector3.Distance(way[0], goal), Is.LessThan(0.01f));
        }

        [Test]
        public void LTurnPath_TakesInnerCornerCleanly()
        {
            // L-shaped corridor: bottom row (c=0..3, r=0) + right column (c=3, r=1..3)
            var mesh = GridMesh(4, 4, 10f, (c, r) => (r == 0 || c == 3) ? 0 : -1);
            var nav = new WalkMeshNav(mesh);
            var way = new List<Vector3>();
            var start = new Vector3(5f, 0f, 5f);
            var goal = new Vector3(35f, 0f, 35f);

            // With zero margin, the funnel pulls tightly to the exact inner corner (30, 0, 10).
            Assert.That(nav.FindPath(start, goal, way, cornerMargin: 0f), Is.True);
            Assert.That(way.Count, Is.EqualTo(2), "zero-margin L-turn should produce exact inner corner plus goal");
            Assert.That(Vector3.Distance(way[0], new Vector3(30f, 0f, 10f)), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(way[1], goal), Is.LessThan(0.01f));

            // With default wall clearance, the inner corner is bevelled smoothly inside the open floor.
            Assert.That(nav.FindPath(start, goal, way), Is.True);
            Assert.That(way.Count, Is.InRange(2, 3));
            Assert.That(Vector3.Distance(way[way.Count - 1], goal), Is.LessThan(0.01f));
            foreach (var pt in way)
            {
                Assert.That(nav.NearestOpenPoint(pt, 0.5f, out _, out _), Is.True, $"waypoint {pt} must lie on open floor");
            }
        }

        [Test]
        public void BlockedMiddle_RoutesAroundAndNeverCrossesBlockedTriangles()
        {
            // 5x5 grid with a 3x3 blocked obstacle in the centre (kinds 1 and 14 mixed)
            var mesh = GridMesh(5, 5, 10f, (c, r) =>
            {
                if (c >= 1 && c <= 3 && r >= 1 && r <= 3) return (c + r) % 2 == 0 ? 1 : 14;
                return 0;
            });
            var nav = new WalkMeshNav(mesh);
            var way = new List<Vector3>();
            var start = new Vector3(5f, 0f, 25f);
            var goal = new Vector3(45f, 0f, 25f);

            Assert.That(nav.FindPath(start, goal, way), Is.True);
            Assert.That(way.Count, Is.GreaterThanOrEqualTo(3), "must route around the blocked 3x3 middle");

            Vector3 prev = start;
            foreach (var pt in way)
            {
                Assert.That(SegmentCrossesBlocked(nav, prev, pt), Is.False, $"segment {prev} -> {pt} crossed blocked floor");
                prev = pt;
            }
            Assert.That(Vector3.Distance(way[way.Count - 1], goal), Is.LessThan(0.01f));
        }

        [Test]
        public void DisconnectedIslands_ReturnsFalse()
        {
            var mesh = GridMesh(3, 1, 10f, (c, _) => c == 1 ? 1 : 0);
            var nav = new WalkMeshNav(mesh);
            var way = new List<Vector3>();
            Assert.That(nav.FindPath(new Vector3(5f, 0f, 5f), new Vector3(25f, 0f, 5f), way), Is.False);
            Assert.That(way.Count, Is.EqualTo(0));
        }

        // ---- raycast tests ------------------------------------------------------------------------------------------

        [Test]
        public void Raycast_HitsOpenTriangleAndSnapsNearbyBlockedClick()
        {
            var mesh = GridMesh(3, 1, 10f, (c, _) => c == 2 ? 1 : 0);
            var nav = new WalkMeshNav(mesh);

            // Direct hit on open cell 0
            var openRay = new Ray(new Vector3(5f, 20f, 5f), Vector3.down);
            Assert.That(nav.Raycast(openRay, out var hit), Is.True);
            Assert.That(hit.Snapped, Is.False);
            Assert.That(Vector3.Distance(hit.Point, new Vector3(5f, 0f, 5f)), Is.LessThan(0.01f));
            Assert.That(nav.IsBlocked(hit.Triangle), Is.False);

            // Hit on blocked cell 2 (x=25, within 24 units of open edge at x=20): snaps to open floor near x<=20
            var blockedRay = new Ray(new Vector3(25f, 20f, 5f), Vector3.down);
            Assert.That(nav.Raycast(blockedRay, out var snapHit, 10f), Is.True);
            Assert.That(snapHit.Snapped, Is.True);
            Assert.That(nav.IsBlocked(snapHit.Triangle), Is.False);
            Assert.That(snapHit.Point.x, Is.LessThanOrEqualTo(20.01f));

            // Ray pointing into sky or far off mesh returns false
            Assert.That(nav.Raycast(new Ray(new Vector3(5f, 20f, 5f), Vector3.up), out _), Is.False);
            Assert.That(nav.Raycast(new Ray(new Vector3(200f, 20f, 5f), Vector3.down), out _, 15f), Is.False);
        }

        [Test]
        public void Raycast_OverlappingFloors_PicksNearestHit()
        {
            // Two stacked open quads: lower at Unity y=0, upper at Unity y=15 (field y=-15).
            var mesh = new WalkMesh
            {
                Vertices = new float[]
                {
                    0, 0, 0,   10, 0, 0,   10, 0, 10,   0, 0, 10,
                    0, -15, 0, 10, -15, 0, 10, -15, 10, 0, -15, 10,
                },
                Triangles = new int[]
                {
                    0, 1, 2, -1, -1, -1, 0,
                    0, 2, 3, -1, -1, -1, 0,
                    4, 5, 6, -1, -1, -1, 0,
                    4, 6, 7, -1, -1, -1, 0,
                }
            };
            var nav = new WalkMeshNav(mesh);
            Assert.That(nav.Raycast(new Ray(new Vector3(5f, 30f, 5f), Vector3.down), out var hit), Is.True);
            Assert.That(hit.Point.y, Is.EqualTo(15f).Within(0.01f));
        }

        // ---- stick steering & camera turn tests ---------------------------------------------------------------------

        [Test]
        public void StickDirection_WithCameraTurn_ProducesSameGameDirectionAcrossModes()
        {
            Vector3 player = new Vector3(0f, 0f, 0f);
            Vector3 corner = new Vector3(12f, 0f, 16f); // world dir = (0.6, 0.8)
            Vector2 gameFwd = new Vector2(0f, 1f);
            Vector2 gameRight = new Vector2(1f, 0f);

            // Game camera: view == game
            Vector2 gameStick = ClickToMoveMath.StickForWaypoint(player, corner, gameFwd, gameRight, true);
            Assert.That(gameStick.x, Is.EqualTo(0.6f).Within(0.02f));
            Assert.That(gameStick.y, Is.EqualTo(0.8f).Within(0.02f));

            // Third / First person rotated by arbitrary angles: Turn applied after yields identical game stick!
            foreach (float yawDeg in new[] { 45f, 90f, 135f, -60f, 180f })
            {
                float rad = yawDeg * Mathf.Deg2Rad;
                Vector2 viewFwd = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
                Vector2 viewRight = new Vector2(viewFwd.y, -viewFwd.x);
                Vector2 viewStick = ClickToMoveMath.StickForWaypoint(player, corner, viewFwd, viewRight, true);
                Vector4 turn = CameraMath.TurnFor(viewFwd, viewRight, gameFwd, gameRight);
                Vector2 turned = CameraMath.Apply(turn, viewStick);
                Assert.That(turned.x, Is.EqualTo(gameStick.x).Within(0.01f), $"yaw {yawDeg} x");
                Assert.That(turned.y, Is.EqualTo(gameStick.y).Within(0.01f), $"yaw {yawDeg} y");
            }
        }

        [Test]
        public void StickDirection_StopsWithinArrivalRadius()
        {
            Vector2 fwd = new Vector2(0f, 1f), right = new Vector2(1f, 0f);
            Vector2 stick = ClickToMoveMath.StickForWaypoint(Vector3.zero, new Vector3(1f, 0f, 1f), fwd, right, true, 3.5f);
            Assert.That(stick, Is.EqualTo(Vector2.zero));
        }

        // ---- cancel & pointer gate tests ----------------------------------------------------------------------------

        [Test]
        public void CancelRules_EveryInterruptCancelsWalk()
        {
            WalkCancelState baseState = new WalkCancelState
            {
                Enabled = true,
                PlayerControl = true,
            };
            Assert.That(ClickToMoveMath.CheckCancel(baseState), Is.EqualTo(WalkCancelReason.None));

            var s = baseState; s.RealKeyPressed = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.KeyInput));

            s = baseState; s.RealStickMoved = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.StickInput));

            s = baseState; s.RealPadButtonPressed = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.PadButton));

            s = baseState; s.MenuOpen = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.MenuOpened));

            s = baseState; s.PlayerControl = false;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.ControlLost));

            s = baseState; s.RoomChanged = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.RoomChanged));

            s = baseState; s.StuckTimedOut = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.Stuck));

            s = baseState; s.Enabled = false;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.Disabled));

            s = baseState; s.CameraFree = true;
            Assert.That(ClickToMoveMath.CheckCancel(s), Is.EqualTo(WalkCancelReason.CameraHeld));
        }

        [Test]
        public void PointerGate_RespectsCameraModeAndLock()
        {
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Game, false, false), Is.True);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Free, false, false), Is.False);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Free, false, true), Is.False);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Third, true, false), Is.False);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.First, true, false), Is.False);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Third, false, false), Is.True);
            Assert.That(ClickToMoveMath.PointerAllowedForCamera(CameraMode.Third, true, true), Is.True);
        }

        // ---- talk target evaluation tests ---------------------------------------------------------------------------

        [Test]
        public void TalkPrediction_PicksNearestFacingTarget()
        {
            var targets = new[]
            {
                new TalkTargetInfo { WorkerId = 5, WorkerType = 1, ActorSlot = 2, PosX = 12f, PosY = 0f, PosZ = 0f, Reach = 18f, HeightBand = 20f, AngleTol = 1.0f },
                new TalkTargetInfo { WorkerId = 9, WorkerType = 1, ActorSlot = 3, PosX = 7f, PosY = 0f, PosZ = 0f, Reach = 18f, HeightBand = 20f, AngleTol = 1.0f },
            };
            // Facing +X (heading = 0): worker 9 is nearer than worker 5 -> worker 9 wins.
            Assert.That(ClickToMoveMath.PredictTalkWinner(targets, 2, Vector3.zero, 0f), Is.EqualTo(9));
            // Facing -X (heading = PI): neither is within AngleTol -> -1.
            Assert.That(ClickToMoveMath.PredictTalkWinner(targets, 2, Vector3.zero, Mathf.PI), Is.EqualTo(-1));
        }

        [Test]
        public void TalkConfirm_OnlyWhenTheGamesCheckPicksTheClickedWorker()
        {
            // review: Confirm starts whatever the game's own check picks; a click on worker 5 with worker 9 nearer and
            // in front (the case above) must not press it, nor may a click with nobody in reach and facing
            var targets = new[]
            {
                new TalkTargetInfo { WorkerId = 5, WorkerType = 1, ActorSlot = 2, PosX = 12f, PosY = 0f, PosZ = 0f, Reach = 18f, HeightBand = 20f, AngleTol = 1.0f },
                new TalkTargetInfo { WorkerId = 9, WorkerType = 1, ActorSlot = 3, PosX = 7f, PosY = 0f, PosZ = 0f, Reach = 18f, HeightBand = 20f, AngleTol = 1.0f },
            };
            int facing = ClickToMoveMath.PredictTalkWinner(targets, 2, Vector3.zero, 0f);
            Assert.That(ClickToMoveMath.ConfirmTalk(facing, 9), Is.True, "the clicked worker is the game's pick");
            Assert.That(ClickToMoveMath.ConfirmTalk(facing, 5), Is.False, "another worker would answer");
            int away = ClickToMoveMath.PredictTalkWinner(targets, 2, Vector3.zero, Mathf.PI);
            Assert.That(ClickToMoveMath.ConfirmTalk(away, 9), Is.False, "nobody in reach and facing");
            // alone in reach, worker 5 is the pick
            Assert.That(ClickToMoveMath.ConfirmTalk(ClickToMoveMath.PredictTalkWinner(targets, 1, Vector3.zero, 0f), 5), Is.True);
        }

        [Test]
        public void Setting_DefaultsOnAndHonorsCommandLineOverrideAndControlsRow()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            Assert.That(prefs.ClickToMove, Is.True, "Click to move defaults on");
            var off = prefs.WithOverrides(k => k == "click-to-move" ? "off" : null, _ => false);
            Assert.That(off.ClickToMove, Is.False);
            var on = off.WithOverrides(k => k == "click-to-move" ? "on" : null, _ => false);
            Assert.That(on.ClickToMove, Is.True);

            var info = FFXU.Runtime.FfxuKeys.Info(FFXU.Runtime.FfxuAction.ClickToMove);
            Assert.That(info.Id, Is.EqualTo("click-to-move"));
            Assert.That(info.Rebindable, Is.False);
            Assert.That(FFXU.Runtime.FfxuKeys.Shown(prefs, FFXU.Runtime.FfxuAction.ClickToMove), Does.Contain("Left click"));
        }

        [Test]
        public void DeflectAroundObstacle_SidestepsBlockingNpcAndIgnoresFarOrBehind()
        {
            Vector2 fwd = new Vector2(0f, 1f);
            // NPC slightly to the right and ahead -> deflects to the left (-X).
            Vector2 steered = ClickToMoveMath.DeflectAroundObstacle(fwd, 30f, new Vector2(2f, 8f), 9.5f);
            Assert.That(steered.x, Is.LessThan(-0.25f));
            Assert.That(steered.y, Is.GreaterThan(0.1f));
            Assert.That(steered.magnitude, Is.EqualTo(1f).Within(1e-4f));

            // NPC behind the player or outside avoidRadius -> unchanged.
            Assert.That(ClickToMoveMath.DeflectAroundObstacle(fwd, 30f, new Vector2(0f, -5f), 9.5f), Is.EqualTo(fwd));
            Assert.That(ClickToMoveMath.DeflectAroundObstacle(fwd, 30f, new Vector2(15f, 8f), 9.5f), Is.EqualTo(fwd));
        }

        // ---- lane B244: a walk ends, arrived or stuck, near any standing character -----------------------------------
        //
        // A walk is run frame by frame as ClickToMoveController.TickActiveWalk runs it, on ClickToMoveMath's rules (the
        // corners, the deflection, the stick, the progress), with a model of the game's movement for the rest: the leader
        // moves along its heading at the stick's speed, its heading turns toward the stick at a limited rate, and the game
        // keeps it out of a circle about a standing character (the leader slides along the circle).

        private enum WalkEnd { Arrived, Stuck, WentOn }

        /// <summary>How a walk run by <see cref="Walk"/> ended.</summary>
        private struct Walked
        {
            public WalkEnd End;
            public double Seconds;
            /// <summary>Corners passed as kept from the leader by a standing character.</summary>
            public int Kept;
            /// <summary>Corners passed in the ordinary way, within <see cref="ClickToMoveMath.CornerRadius"/>.</summary>
            public int Reached;
            /// <summary>The leader's distance to the first corner when it was passed.</summary>
            public float FirstCornerDistance;
            /// <summary>Frames in which the game's circle, not the walk's steering, kept the leader off a character.</summary>
            public int Held;
        }

        /// <summary>The Great Hall of lane B240's run: Auron (c006) at (-11.7, -55.5), the game keeping the leader 8.5 units
        /// from him, and a walk from (-9, -64) whose first corner stands 3.8 units from him: the leader comes no closer to
        /// it than 4.7, and <see cref="ClickToMoveMath.CornerRadius"/> is 4.5.</summary>
        private static readonly Vector2[] HallCorners = { new Vector2(-12.9f, -59.1f), new Vector2(-30f, -61f), new Vector2(-42f, -61.6f) };
        private static readonly Vector2[] Auron = { new Vector2(-11.7f, -55.5f) };

        private static bool Kept(Vector2 leader, Vector2 corner, Vector2[] standing)
        {
            for (int i = 0; i < standing.Length; i++)
                if (ClickToMoveMath.CornerKeptAway(leader, corner, standing[i])) return true;
            return false;
        }

        /// <summary>The leader's step: the game's circle about each standing character slides it along the circle, and where
        /// the room has walls (<paramref name="floor"/>: where the leader may stand) a step that would leave the floor is
        /// taken in its x part, else its z part (it slides along the wall); a place the walls and the circles leave no room
        /// for is not entered.</summary>
        private static Vector2 Step(Vector2 from, Vector2 step, Vector2[] standing, float keepOut, Func<Vector2, bool>? floor, ref Walked walked)
        {
            bool Free(Vector2 q)
            {
                if (floor != null && !floor(q)) return false;
                for (int i = 0; i < standing.Length; i++)
                    if ((q - standing[i]).sqrMagnitude < keepOut * keepOut - 1e-3f) return false;
                return true;
            }
            Vector2[] parts = { step, new Vector2(step.x, 0f), new Vector2(0f, step.y) };
            for (int i = 0; i < parts.Length; i++)
            {
                Vector2 q = from + parts[i];
                bool held = false;
                for (int c = 0; c < standing.Length; c++)
                {
                    if ((q - standing[c]).sqrMagnitude >= keepOut * keepOut) continue;
                    q = Slide(from, parts[i], standing[c], keepOut);
                    held = true;
                }
                if (floor == null) { if (held) walked.Held++; return q; }
                if (!floor(from + parts[i])) continue;
                if (Free(q)) { if (held) walked.Held++; return q; }
            }
            walked.Held++;
            return from;
        }

        /// <summary>The game's keep-out: a step that would enter the circle about <paramref name="centre"/> slides along it by
        /// the step's tangential part; a step that leaves the circle goes free.</summary>
        private static Vector2 Slide(Vector2 from, Vector2 step, Vector2 centre, float radius)
        {
            Vector2 radial = from - centre;
            float m = radial.magnitude;
            if (m < 1e-4f) return from;
            Vector2 outward = radial / m, tangent = new Vector2(-outward.y, outward.x);
            float inward = -Vector2.Dot(step, outward), along = Vector2.Dot(step, tangent);
            if (inward <= 0f) return from + step;
            float angle = along / radius;
            return centre + radius * (outward * Mathf.Cos(angle) + tangent * Mathf.Sin(angle));
        }

        /// <summary>
        /// Walks from <paramref name="start"/> through <paramref name="corners"/> (the last is the goal) past
        /// <paramref name="standing"/> characters the game keeps the leader <paramref name="keepOut"/> units from, at 41
        /// units a second (the hall's walks: 87 units in 2.1 s), 60 frames a second, until it ends or <paramref name="limit"/>
        /// seconds pass. With <paramref name="turnRate"/> the leader starts facing <paramref name="heading"/> degrees and its
        /// heading turns no faster than that many degrees a second. With <paramref name="floor"/> the room has walls: the
        /// leader may stand only where it says so, and a step that would cross a wall slides along it.
        /// </summary>
        private static Walked Walk(
            Vector2 start,
            Vector2[] corners,
            Vector2[] standing,
            float keepOut,
            float turnRate = 0f,
            float heading = 0f,
            double limit = 10.0,
            Func<Vector2, bool>? floor = null)
        {
            const double dt = 1.0 / 60.0;
            const float speed = 41f;
            Vector2 viewForward = new Vector2(0f, 1f), viewRight = new Vector2(1f, 0f);
            Vector2 p = start;
            float facing = heading * Mathf.Deg2Rad;
            int index = 0, keptCorner = -1;
            double now = 0.0;
            var walked = new Walked { End = WalkEnd.WentOn };
            var progress = ClickToMoveMath.WalkProgress.Begin(p, (p - corners[0]).magnitude, now);
            while (now < limit)
            {
                // 1. Corners, as ClickToMoveController.AdvanceCorners.
                while (index < corners.Length - 1)
                {
                    float toCorner = (p - corners[index]).magnitude;
                    bool kept = toCorner > ClickToMoveMath.CornerRadius;
                    if (kept)
                    {
                        // A kept corner is held from the first moment the leader is as close as the circle allows, and
                        // passed once the leader has settled (the review of lane B244).
                        if (Kept(p, corners[index], standing)) keptCorner = index;
                        if (keptCorner != index || !progress.Settled(now)) break;
                        walked.Kept++;
                    }
                    else walked.Reached++;
                    if (index == 0) walked.FirstCornerDistance = toCorner;
                    index++;
                    keptCorner = -1;
                    if (kept) progress = ClickToMoveMath.WalkProgress.Begin(p, (p - corners[index]).magnitude, now);   // both measures afresh
                    else progress.Waypoint((p - corners[index]).magnitude, now);
                }
                bool isFinal = index == corners.Length - 1;
                float dist = (p - corners[index]).magnitude;

                // 2. Stuck, then arrival.
                if (progress.Stuck(p, dist, now))
                {
                    walked.End = WalkEnd.Stuck;
                    walked.Seconds = now;
                    return walked;
                }
                if (isFinal && dist <= ClickToMoveMath.ArriveRadius)
                {
                    walked.End = WalkEnd.Arrived;
                    walked.Seconds = now;
                    return walked;
                }

                // 3. Steering: the stick toward the waypoint, deflected round the characters.
                Vector2 dir = (corners[index] - p) / dist;
                for (int i = 0; i < standing.Length; i++)
                    dir = ClickToMoveMath.DeflectAroundObstacle(dir, dist, standing[i] - p);
                Vector2 stick = ClickToMoveMath.StickForDirection(dir, dist, viewForward, viewRight, isFinal);
                if (turnRate > 0f)
                {
                    float diff = CameraMath.WrapRadians(Mathf.Atan2(dir.y, dir.x) - facing);
                    float turn = turnRate * Mathf.Deg2Rad * (float)dt;
                    facing += Mathf.Clamp(diff, -turn, turn);
                    dir = new Vector2(Mathf.Cos(facing), Mathf.Sin(facing));
                }
                Vector2 step = dir * (speed * stick.magnitude * (float)dt);

                // 4. The game's circle about each standing character, and its walls.
                p = Step(p, step, standing, keepOut, floor, ref walked);
                now += dt;
            }
            walked.Seconds = now;
            return walked;
        }

        [Test]
        public void CornerKeptAway_OnlyInsideTheAvoidCircleAndOnceAsCloseAsItAllows()
        {
            Vector2 corner = HallCorners[0], auron = Auron[0];
            // The corner is 3.8 from Auron: the avoid circle lets the leader come 9.5 - 3.8 = 5.7 from it.
            Assert.That(ClickToMoveMath.CornerKeptAway(new Vector2(-9f, -64f), corner, auron), Is.False, "6.3 from it: not yet");
            Assert.That(ClickToMoveMath.CornerKeptAway(corner + new Vector2(-5.7f, 0f), corner, auron), Is.True, "as close as the circle allows");
            // A corner with no character within AvoidRadius less CornerRadius of it is reached in the ordinary way only.
            Assert.That(ClickToMoveMath.CornerKeptAway(corner + new Vector2(-9.5f, 0f), corner, corner + new Vector2(5f, 0f)), Is.False,
                "a character 5 from it leaves the corner reachable");
            Assert.That(ClickToMoveMath.CornerKeptAway(new Vector2(0f, 0f), new Vector2(0f, 60f), new Vector2(3f, 30f)), Is.False,
                "an ordinary detour's corner, 30 from the character");
        }

        // The leader passes the kept corner from where it stood pinned, facing it, and turns to the next one: turning no
        // faster than 180 degrees a second (a circle of 13 units) it then circles that corner instead (the review of lane
        // B244; the lane's at-once pass left it moving). The game's own turning is not this model's.
        [TestCase(0f, 0f)]
        [TestCase(270f, 90f)]
        public void ACornerKeptByAStandingCharacterIsPassedAndTheWalkArrives(float turnRate, float heading)
        {
            Walked walked = Walk(new Vector2(-9f, -64f), HallCorners, Auron, 8.5f, turnRate, heading);
            Assert.That(walked.End, Is.EqualTo(WalkEnd.Arrived), "the hall's walk ends arrived, not at a time bound");
            Assert.That(walked.Seconds, Is.LessThanOrEqualTo(10.0));
            Assert.That(walked.Kept, Is.EqualTo(1), "the corner Auron keeps the leader from is passed as kept away");
            Assert.That(walked.Reached, Is.EqualTo(1), "the next corner is reached in the ordinary way");
            Assert.That(walked.Seconds, Is.GreaterThanOrEqualTo(ClickToMoveMath.StuckSeconds), "the corner is passed only once the leader has settled: StuckSeconds at least");
        }

        /// <summary>An L-shaped corridor: an arm 60 long and 12 wide, turning up into one 12 wide; the path's corner 2 inside
        /// the bend's inner corner.</summary>
        private static readonly Func<Vector2, bool> LCorridor = p =>
            (p.x >= 0f && p.x <= 60f && p.y >= 0f && p.y <= 12f) || (p.x >= 0f && p.x <= 12f && p.y >= 0f && p.y <= 60f);

        [Test]
        public void ACornerTheLeaderStillComesCloserToIsNotPassedAsKept()
        {
            // The review of lane B244. The game keeps the leader off a character by that character's own circle, which can
            // be narrower than the walk's avoid radius and leave a corner reachable that a character stands 4.1 from, just
            // round the bend. Passed as kept at once, the leader cut the bend, was steered into the top wall, and the walk
            // ended stuck where the rule of before arrived. A kept corner is passed only once the leader has settled
            // (for StuckSeconds it neither moved nor came closer), and here it closes on it all along.
            Walked walked = Walk(new Vector2(56f, 6f), new[] { new Vector2(10f, 10f), new Vector2(6f, 56f) },
                new[] { new Vector2(11f, 14f) }, 8.5f, floor: LCorridor);
            Assert.That(walked.End, Is.EqualTo(WalkEnd.Arrived), "the walk round the bend arrives");
            Assert.That(walked.Kept, Is.Zero, "the leader came closer to the corner all along: it is reached, not given up");
            Assert.That(walked.Reached, Is.EqualTo(1), "the corner is reached in the ordinary way");
            Assert.That(walked.FirstCornerDistance, Is.LessThanOrEqualTo(ClickToMoveMath.CornerRadius));
        }

        [Test]
        public void ACharacterTheGameKeepsTheLeaderFurtherFromEndsTheWalkStuck()
        {
            // The game's circle about a character can be wider than the walk's avoid radius: the corner is then kept from
            // the leader by more than that radius allows, no rule passes it, and the walk ends stuck all the same.
            Walked walked = Walk(new Vector2(-9f, -64f), HallCorners, Auron, 12f);
            Assert.That(walked.End, Is.EqualTo(WalkEnd.Stuck));
            Assert.That(walked.Kept, Is.Zero);
            Assert.That(walked.Seconds, Is.LessThanOrEqualTo(ClickToMoveMath.CirclingSeconds + ClickToMoveMath.StuckSeconds));
        }

        [Test]
        public void AWalkThatCirclesWithoutClosingOnItsCornerIsStuck()
        {
            // A leader swinging along a standing character's circle, as in the hall: it goes on moving (the rule of before,
            // net movement, never fires) and never comes closer to the corner than the circle allows.
            Vector2 corner = HallCorners[0];
            float radius = ClickToMoveMath.CornerRadius + 0.2f;   // the hall: 4.7 against 4.5
            const double dt = 1.0 / 60.0;
            const float speed = 41f;
            Vector2 On(float angle) => corner + radius * new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
            var progress = ClickToMoveMath.WalkProgress.Begin(On(0f), radius, 0.0);
            Vector2 anchor = On(0f);
            double movedAt = 0.0, stuckAt = -1.0, settledAt = -1.0;
            double bound = ClickToMoveMath.CirclingSeconds + ClickToMoveMath.StuckSeconds;
            for (int f = 1; f * dt <= bound && stuckAt < 0.0; f++)
            {
                double now = f * dt;
                Vector2 leader = On((float)(now * speed / radius));   // round and round at walking speed
                if ((leader - anchor).sqrMagnitude >= ClickToMoveMath.ProgressDistance * ClickToMoveMath.ProgressDistance)
                {
                    anchor = leader;
                    movedAt = now;
                }
                // The corners are read before the stuck rule (ClickToMoveController.TickActiveWalk).
                if (now < ClickToMoveMath.StuckSeconds - dt)
                    Assert.That(progress.Settled(now), Is.False, $"not settled before {ClickToMoveMath.StuckSeconds} s: at {now:F2}");
                else if (settledAt < 0.0 && progress.Settled(now))
                    settledAt = now;
                if (now < ClickToMoveMath.CirclingSeconds - dt)
                    Assert.That(progress.Stuck(leader, radius, now), Is.False, $"not stuck before {ClickToMoveMath.CirclingSeconds} s: at {now:F2}");
                else if (progress.Stuck(leader, radius, now))
                    stuckAt = now;
            }
            Assert.That(stuckAt, Is.GreaterThanOrEqualTo(0.0), "circling for CirclingSeconds ends the walk stuck");
            Assert.That(stuckAt - movedAt, Is.LessThan(ClickToMoveMath.StuckSeconds), "the leader was moving all along");
            // The review of lane B244: a corner a character keeps from a circling leader is passed once it is settled.
            Assert.That(settledAt, Is.GreaterThanOrEqualTo(0.0), "circling for StuckSeconds settles the leader");
            Assert.That(stuckAt - settledAt, Is.GreaterThanOrEqualTo(ClickToMoveMath.CirclingSeconds - ClickToMoveMath.StuckSeconds - dt),
                "settled long before stuck: the corner is passed where the walk would have ended stuck");
        }

        [Test]
        public void WalkProgress_KeepsTheRuleForALeaderThatStopsAndLetsAWalkTurnRound()
        {
            // A leader against a wall (no movement) is stuck after StuckSeconds, as before.
            var still = ClickToMoveMath.WalkProgress.Begin(Vector2.zero, 100f, 0.0);
            bool stillStuck = false, stillSettled = false;
            for (int f = 1; f <= 67; f++)
            {
                stillSettled |= still.Settled(f / 60.0);
                stillStuck = still.Stuck(new Vector2(0.3f, 0.4f), 99.5f, f / 60.0);
                if (f == 60) Assert.That(stillStuck || stillSettled, Is.False, "one second without movement: neither stuck nor settled");
            }
            Assert.That(stillStuck, Is.True, "1.1 s without ProgressDistance of movement");
            Assert.That(stillSettled, Is.True, "and settled: a corner kept from a leader that stopped is passed, not ended stuck");

            // A walk may turn round: a leader going away from its waypoint for a second, then closing on it for good
            // (the waypoint 1,200 off).
            float TurnZ(double now) => now < 1.0 ? (float)(-41.0 * now) : (float)(-41.0 + 41.0 * (now - 1.0));
            var turned = ClickToMoveMath.WalkProgress.Begin(Vector2.zero, 1200f, 0.0);
            bool turnedStuck = false;
            for (int f = 1; f <= 60 * 30; f++) turnedStuck |= turned.Stuck(new Vector2(0f, TurnZ(f / 60.0)), 1200f - TurnZ(f / 60.0), f / 60.0);
            Assert.That(turnedStuck, Is.False, "a second away, then closing on and on");

            // One that goes away for good is stuck by CirclingSeconds.
            var away = ClickToMoveMath.WalkProgress.Begin(Vector2.zero, 10f, 0.0);
            bool awayStuck = false, awaySettled = false;
            for (int f = 1; f <= 60 * 10; f++)
            {
                bool settled = away.Settled(f / 60.0);
                if (f == 60) Assert.That(settled, Is.False, "a second without closing: not settled yet");
                if (f == 72) Assert.That(settled, Is.True, "1.2 s without closing: settled, while it moves");
                awaySettled |= settled;
                awayStuck |= away.Stuck(new Vector2(0f, (float)(-41.0 * f / 60.0)), 10f + (float)(41.0 * f / 60.0), f / 60.0);
            }
            Assert.That(awayStuck, Is.True, "moving, but from the waypoint");
            Assert.That(awaySettled, Is.True);
        }

        [TestCase(0f, 0f)]
        [TestCase(180f, 0f)]
        [TestCase(360f, 180f)]
        public void AnOrdinaryDetourRoundACharacterStillArrivesByItsCorner(float turnRate, float heading)
        {
            // A bend 30 units from a character who stands beside the first leg: the walk steps aside round her and goes
            // through the bend, as before.
            var corners = new[] { new Vector2(0f, 60f), new Vector2(40f, 60f) };
            var standing = new[] { new Vector2(3f, 30f) };
            Walked walked = Walk(Vector2.zero, corners, standing, 8.5f, turnRate, heading);
            Assert.That(walked.End, Is.EqualTo(WalkEnd.Arrived));
            Assert.That(walked.Kept, Is.Zero, "no character keeps the leader from the bend");
            Assert.That(walked.Reached, Is.EqualTo(1), "the bend is reached in the ordinary way");
            Assert.That(walked.FirstCornerDistance, Is.LessThanOrEqualTo(ClickToMoveMath.CornerRadius));
            Assert.That(walked.Held, Is.Zero, "the walk's own steering stepped aside: the game's circle never had to");
        }
    }
}
