// FFXU (lane B366, blitz-diagonals): live 8-direction keyboard and gamepad probe in a blitzball match.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.SelfTests
{
    internal sealed partial class BlitzSelfTest
    {
        internal const float ManualAMaxArrowErrDeg = 2f;

        /// <summary>Lane B368: Manual A probe gate — every direction's radar arrow must sit within 2° of expected.</summary>
        internal static bool ManualAArrowWithinTolerance(bool hasArrow, float errArrowVsExpected) =>
            hasArrow && !float.IsNaN(errArrowVsExpected) && Mathf.Abs(errArrowVsExpected) <= ManualAMaxArrowErrDeg;

        private readonly struct DirSpec
        {
            public readonly string Name;
            public readonly Key[] Keys;
            public readonly Vector2 Stick;
            // Expected screen angle in UIElements space (deg, atan2(screenY, screenX): R=0, DR=45, D=90, DL=135, L=180, UL=-135, U=-90, UR=-45)
            public readonly float ExpectedRadarDeg;

            public DirSpec(string name, Key[] keys, Vector2 stick, float expectedRadarDeg)
            {
                Name = name;
                Keys = keys;
                Stick = stick;
                ExpectedRadarDeg = expectedRadarDeg;
            }
        }

        private static readonly DirSpec[] EightDirs =
        {
            new DirSpec("U",  new[] { Key.UpArrow },                     new Vector2( 0f,  1f),           -90f),
            new DirSpec("UR", new[] { Key.UpArrow, Key.RightArrow },     new Vector2( 0.7071f,  0.7071f), -45f),
            new DirSpec("R",  new[] { Key.RightArrow },                  new Vector2( 1f,  0f),             0f),
            new DirSpec("DR", new[] { Key.DownArrow, Key.RightArrow },   new Vector2( 0.7071f, -0.7071f),  45f),
            new DirSpec("D",  new[] { Key.DownArrow },                   new Vector2( 0f, -1f),              90f),
            new DirSpec("DL", new[] { Key.DownArrow, Key.LeftArrow },    new Vector2(-0.7071f, -0.7071f), 135f),
            new DirSpec("L",  new[] { Key.LeftArrow },                   new Vector2(-1f,  0f),             180f),
            new DirSpec("UL", new[] { Key.UpArrow, Key.LeftArrow },      new Vector2(-0.7071f,  0.7071f),-135f),
        };

        private static float ScreenDeg(Vector2 screenDir) =>
            screenDir.sqrMagnitude > 1e-8f ? Mathf.Atan2(screenDir.y, screenDir.x) * Mathf.Rad2Deg : float.NaN;

        private static float CameraFlatYawDeg(Snapshot s)
        {
            float rad = BlitzRadar.CameraFlatYaw(s.Camera.Eye, s.Camera.Target);
            return float.IsNaN(rad) ? float.NaN : rad * Mathf.Rad2Deg;
        }

        private static string SentKeysText(GameInput input)
        {
            string s = "";
            if (input.SentKeyForTest(0xc8)) s += "U";
            if (input.SentKeyForTest(0xd0)) s += "D";
            if (input.SentKeyForTest(0xcb)) s += "L";
            if (input.SentKeyForTest(0xcd)) s += "R";
            return s.Length > 0 ? s : "-";
        }

        private static bool HasBlockingMessage(Snapshot s)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                if (m.Choice >= 0 && (m.Flags >> 8) > 0) return true;
                if ((m.Mode & 0x10) != 0) return true;
            }
            return false;
        }

        private static bool OpenPlayWithOurBall(Snapshot? s, BlitzState st, bool requirePlayerControl = false) =>
            s != null && st.Active && !st.MenuUp && !HasBlockingMessage(s) && !s.World.Fading
            && st.HolderKnown && st.HolderIsOurs && (!requirePlayerControl || s.World.PlayerControl);

        /// <summary>
        /// Answers any blocking blitzball menu during the diagonal probe: picks Movement row <paramref name="wantMode"/>
        /// on the Triangle menu (messages 0..2), Formation row 0 on Formation (3..10), Dribble/No Break when an
        /// encounter interrupts our swimmer, and Confirm on plain waiting windows.
        /// </summary>
        private static int DiagonalMenuKey(Snapshot s, BlitzState st, int wantMode)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                int msg = st.MessageIn(m.Window);
                if (m.Choice >= 0 && rows > 0)
                {
                    if (msg >= 0 && msg <= 2 && rows >= 3)
                    {
                        if (m.Choice < wantMode) return DownScan;
                        if (m.Choice > wantMode) return UpScan;
                        return ConfirmScan;
                    }
                    if (msg >= 3 && msg <= 10)
                    {
                        return m.Choice > 0 ? UpScan : ConfirmScan;
                    }
                    if (msg >= 18 && msg <= 25 && rows >= 3)
                    {
                        // Action Commands: row 2 = Dribble so our swimmer keeps the ball
                        int dribble = rows - 1;
                        if (m.Choice < dribble) return DownScan;
                        if (m.Choice > dribble) return UpScan;
                        return ConfirmScan;
                    }
                    return ConfirmScan;
                }
                if ((m.Mode & 0x10) != 0) return ConfirmScan;
            }
            return 0;
        }

        /// <summary>Waits until our team holds the ball in open play and Movement equals <paramref name="wantMode"/>.</summary>
        private IEnumerator WaitForControlMode(GameHost host, Ui ui, int wantMode, double timeoutSec)
        {
            var radar = ui.Blitz;
            double deadline = Time.realtimeSinceStartupAsDouble + timeoutSec;
            uint lastTap = 0;
            uint lastTri = 0;
            // Speed up waiting (opponent possessions, menus, halftime, tackle animations) and restore 1x for measurements.
            host.Game!.SetSpeed(4);
            try
            {
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return null;
                    var s = host.View.Current;
                    var st = radar.State;
                    if (s == null) continue;
                    // If halftime arrived (room 212 results -> room 347 setup -> room 62 2nd half), tap through to resume match.
                    if (s.World.Map != MatchRoom)
                    {
                        if (unchecked(s.Update - lastTap) >= 15)
                        {
                            int nav = KeyFor(s, ui, -1, _exhibition, out _);
                            if (nav != 0) { lastTap = s.Update; host.TapUpdates(nav, 2); }
                        }
                        continue;
                    }
                    if (!st.Active) continue;

                    if (HasBlockingMessage(s) || st.MenuUp)
                    {
                        if (unchecked(s.Update - lastTap) >= 12)
                        {
                            int key = DiagonalMenuKey(s, st, wantMode);
                            if (key != 0)
                            {
                                lastTap = s.Update;
                                host.TapUpdates(key, 2);
                            }
                        }
                        continue;
                    }
                    if (!st.HolderKnown || !st.HolderIsOurs || s.World.Fading) continue;
                    if (st.Movement == wantMode)
                    {
                        if (wantMode == BlitzState.MovementAuto || s.World.PlayerControl) yield break;
                        continue;
                    }
                    if (unchecked(s.Update - lastTri) >= 24)
                    {
                        lastTri = s.Update;
                        host.TapUpdates(TriangleScan, 3);
                        Log($"diag: requested Triangle menu to switch movement {st.Movement} -> {wantMode} (u{s.Update})");
                    }
                }
            }
            finally
            {
                host.Game!.SetSpeed(1);
            }
        }

        /// <summary>
        /// Lane B368: captures the current radar state in both Remastered and Classic looks while holding pause so the
        /// two looks show the exact same frame. No-op unless <c>--blitz-shots</c> is set.
        /// </summary>
        private IEnumerator CaptureModePictures(GameHost host, BlitzRadar radar, string modeSlug)
        {
            if (_shots == null) yield break;
            bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;
            bool held = host.HoldPause(this, true);
            try
            {
                if (held) { yield return null; yield return null; }
                bool[] looks = FFXU.Runtime.Looks.LiveLook.Switchable ? new[] { false, true } : new[] { classic0 };
                foreach (bool classic in looks)
                {
                    if (FFXU.Runtime.Looks.LiveLook.Classic != classic)
                        FFXU.Runtime.Looks.LiveLook.Set(classic, "blitz self-test");
                    for (int i = 0; i < 12; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    string look = FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";
                    string path = System.IO.Path.Combine(_shots, $"{_shot++:D3}-mode-{modeSlug}-{look}.png");
                    if (Shoot(path))
                    {
                        float cueRad = BlitzRadar.ShowManualBCue(radar.State)
                            ? BlitzRadar.ManualBForwardAngle(radar.State.CameraYaw, radar.Attack)
                            : float.NaN;
                        Log(string.Format(CultureInfo.InvariantCulture,
                            "mode-shot {0} look={1} size={2}x{3} movement={4} label='{5}' cue={6} camYaw={7:F1}deg cueDeg={8:F1}deg radar={9}",
                            path, look, Screen.width, Screen.height, radar.State.Movement, radar.ModeLabelTextForTest,
                            BlitzRadar.ShowManualBCue(radar.State),
                            radar.State.HasCameraYaw ? radar.State.CameraYaw * Mathf.Rad2Deg : float.NaN,
                            float.IsNaN(cueRad) ? float.NaN : cueRad * Mathf.Rad2Deg,
                            radar.Box.worldBound));
                    }
                }
            }
            finally
            {
                if (FFXU.Runtime.Looks.LiveLook.Classic != classic0)
                    FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz self-test");
                if (held) host.HoldPause(this, false);
            }
            yield return null;
        }

        private IEnumerator DiagonalsDrill(GameHost host, Ui ui)
        {
            var radar = ui.Blitz;
            using var input = new SelfTestInput("BlitzDiagKeyboard", "BlitzDiagPad");
            input.EnsureKeyboard();
            input.EnsurePad();
            // Let InputSystem register the virtual pad before we start sampling.
            input.ReleaseKeys();
            input.ReleasePad();
            yield return null;
            yield return null;

            string? modeArg = GameSettings.Arg("blitz-diagonals-mode");
            bool shotsOnly = string.Equals(modeArg, "shots", StringComparison.OrdinalIgnoreCase);
            int[] modes = shotsOnly ? new[] { 1, 2 }
                : modeArg == "1" ? new[] { 1 }
                : modeArg == "2" ? new[] { 2 }
                : new[] { 1, 2 };
            string[] devices = { "kb", "pad-stick" };
            int measured = 0;
            int manualAFailures = 0;
            int total = shotsOnly ? 0 : modes.Length * devices.Length * EightDirs.Length;

            try
            {
                // Lane B368: when --blitz-shots is set, capture Auto (mode 0) in both looks first.
                if (_shots != null)
                {
                    yield return WaitForControlMode(host, ui, BlitzState.MovementAuto, 45.0);
                    if (radar.State.Active && radar.State.Movement == BlitzState.MovementAuto)
                        yield return CaptureModePictures(host, radar, "auto");
                }

                foreach (int mode in modes)
                {
                    string modeName = mode == 1 ? "ManualA" : "ManualB";
                    string modeSlug = mode == 1 ? "manual-a" : "manual-b";
                    Log($"diag: === mode {mode} ({modeName}) ===");
                    if (_shots != null)
                    {
                        yield return WaitForControlMode(host, ui, mode, 45.0);
                        if (radar.State.Active && radar.State.Movement == mode)
                            yield return CaptureModePictures(host, radar, modeSlug);
                    }
                    if (shotsOnly) continue;
                    foreach (string dev in devices)
                    {
                        for (int di = 0; di < EightDirs.Length; di++)
                        {
                            var spec = EightDirs[di];
                            bool ok = false;
                            for (int attempt = 0; attempt < 8 && !ok; attempt++)
                            {
                                input.ReleaseKeys();
                                input.ReleasePad();
                                yield return WaitForControlMode(host, ui, mode, 45.0);
                                var s0 = host.View.Current;
                                var st0 = radar.State;
                                if (!OpenPlayWithOurBall(s0, st0, requirePlayerControl: true) || st0.Movement != mode)
                                {
                                    Log($"diag: mode={mode} dev={dev} dir={spec.Name} attempt={attempt}: could not reach open play (map={s0?.World.Map} move={st0.Movement} holder={st0.Holder} ctl={s0?.World.PlayerControl} menu={st0.MenuUp})");
                                    continue;
                                }

                                // Brief neutral settle so previous direction's levels decay.
                                double settleEnd = Time.realtimeSinceStartupAsDouble + 0.15;
                                while (Time.realtimeSinceStartupAsDouble < settleEnd) yield return null;
                                s0 = host.View.Current;
                                st0 = radar.State;
                                if (!OpenPlayWithOurBall(s0, st0, requirePlayerControl: true) || st0.Movement != mode) continue;

                                int holder = st0.Holder;
                                float startX = st0.X[holder], startZ = st0.Z[holder];
                                float midX = startX, midZ = startZ;
                                bool hasMid = false;
                                uint startUpdate = s0!.Update;
                                float camYaw0 = CameraFlatYawDeg(s0);

                                // Hold the direction for 1.0 s of game time (30 updates at 1x).
                                double holdStart = Time.realtimeSinceStartupAsDouble;
                                bool interrupted = false;
                                string sentKeys = "-";
                                ushort sentPadBtn = 0;
                                short sentLx = 0, sentLy = 0;
                                bool sampledSent = false;

                                while (true)
                                {
                                    if (dev == "kb") input.Press(spec.Keys);
                                    else input.SendPad(new GamepadState { leftStick = spec.Stick });

                                    yield return null;
                                    double elapsed = Time.realtimeSinceStartupAsDouble - holdStart;
                                    var cur = host.View.Current;
                                    var st = radar.State;
                                    if (!OpenPlayWithOurBall(cur, st, requirePlayerControl: true) || st.Holder != holder || st.Movement != mode)
                                    {
                                        interrupted = true;
                                        break;
                                    }
                                    if (!sampledSent && elapsed >= 0.2)
                                    {
                                        sampledSent = true;
                                        sentKeys = SentKeysText(host.Input);
                                        var ps = host.Input.SentPadForTest(0);
                                        sentPadBtn = ps.Buttons;
                                        sentLx = ps.ThumbLX;
                                        sentLy = ps.ThumbLY;
                                    }
                                    if (!hasMid && elapsed >= 0.4)
                                    {
                                        hasMid = true;
                                        midX = st.X[holder];
                                        midZ = st.Z[holder];
                                    }
                                    if (elapsed >= 1.0 && unchecked(cur!.Update - startUpdate) >= 24) break;
                                    if (elapsed >= 3.0) break;
                                }

                                input.ReleaseKeys();
                                input.ReleasePad();

                                if (interrupted)
                                {
                                    Log($"diag: mode={mode} dev={dev} dir={spec.Name} attempt={attempt} interrupted (ctl={host.View.Current?.World.PlayerControl} menu={radar.State.MenuUp} holder={radar.State.Holder}); retrying");
                                    continue;
                                }

                                var s1 = host.View.Current!;
                                var st1 = radar.State;
                                float endX = st1.X[holder], endZ = st1.Z[holder];
                                float dxFull = endX - startX, dzFull = endZ - startZ;
                                float dxSteady = endX - midX, dzSteady = endZ - midZ;
                                float distSteady = Mathf.Sqrt(dxSteady * dxSteady + dzSteady * dzSteady);
                                float distFull = Mathf.Sqrt(dxFull * dxFull + dzFull * dzFull);
                                if (distFull < 10f)
                                {
                                    Log($"diag: mode={mode} dev={dev} dir={spec.Name} attempt={attempt} dist={distFull:F1} < 10 (wall/cutscene); retrying");
                                    continue;
                                }
                                float moveDx = distSteady >= 2f ? dxSteady : dxFull;
                                float moveDz = distSteady >= 2f ? dzSteady : dzFull;
                                Vector2 moveRadarVec = BlitzRadar.ScreenHeading(moveDx, moveDz, radar.Attack);
                                float moveRadarDeg = ScreenDeg(moveRadarVec);

                                bool hasYaw = st1.HasYaw(holder);
                                float gameYawRad = hasYaw ? st1.Yaw[holder] : float.NaN;
                                float gameYawDeg = hasYaw ? gameYawRad * Mathf.Rad2Deg : float.NaN;
                                bool hasArrow = radar.Heading(holder, out float ahx, out float ahz);
                                Vector2 arrowScreen = hasArrow ? BlitzRadar.ScreenHeading(ahx, ahz, radar.Attack) : Vector2.zero;
                                float arrowRadarDeg = ScreenDeg(arrowScreen);
                                float errArrowVsExpected = Mathf.DeltaAngle(spec.ExpectedRadarDeg, arrowRadarDeg);
                                float errMoveVsExpected = Mathf.DeltaAngle(spec.ExpectedRadarDeg, moveRadarDeg);
                                float errArrowVsMove = Mathf.DeltaAngle(moveRadarDeg, arrowRadarDeg);
                                float camYaw1 = CameraFlatYawDeg(s1);
                                bool cueShown = BlitzRadar.ShowManualBCue(st1);
                                float cueDeg = cueShown ? BlitzRadar.ManualBForwardAngle(st1.CameraYaw, radar.Attack) * Mathf.Rad2Deg : float.NaN;

                                Log(string.Format(CultureInfo.InvariantCulture,
                                    "diag: mode={0}({1}) label='{27}' cue={28}({29:F1}deg) dev={2} dir={3} holder={4} sent=[keys:{5} pad:0x{6:x4} lx:{7} ly:{8} turn:{9}] "
                                    + "camYaw={10:F1}->{11:F1} attack=({12:F0},{13:F0}) "
                                    + "gameYaw={14:F1}deg arrowRadar={15:F1}deg moveRadar={16:F1}deg expRadar={17:F1}deg "
                                    + "err(arrow-exp={18:+0.0;-0.0;0.0} move-exp={19:+0.0;-0.0;0.0} arrow-move={20:+0.0;-0.0;0.0}) "
                                    + "dPos=({21:F1},{22:F1}) dist={23:F1}/{24:F1} u={25}->{26}",
                                    mode, modeName, dev, spec.Name, holder,
                                    sentKeys, sentPadBtn, sentLx, sentLy, GameInput.Turn,
                                    camYaw0, camYaw1, radar.Attack.x, radar.Attack.y,
                                    gameYawDeg, arrowRadarDeg, moveRadarDeg, spec.ExpectedRadarDeg,
                                    errArrowVsExpected, errMoveVsExpected, errArrowVsMove,
                                    moveDx, moveDz, distSteady, distFull, startUpdate, s1.Update,
                                    radar.ModeLabelTextForTest, cueShown, cueDeg));

                                if (mode == BlitzState.MovementManualA && !ManualAArrowWithinTolerance(hasArrow, errArrowVsExpected))
                                {
                                    manualAFailures++;
                                    Log(string.Format(CultureInfo.InvariantCulture,
                                        "diag: FAIL mode=1(ManualA) dev={0} dir={1}: |err(arrow-exp)|={2:F2}deg > {3:F1}deg (hasArrow={4})",
                                        dev, spec.Name, Mathf.Abs(errArrowVsExpected), ManualAMaxArrowErrDeg, hasArrow));
                                }

                                measured++;
                                ok = true;
                            }
                        }
                    }
                }
            }
            finally
            {
                input.ReleaseKeys();
                input.ReleasePad();
            }

            bool pass = measured == total && manualAFailures == 0;
            Finish(pass, shotsOnly
                ? "diagonals mode shots captured"
                : $"diagonals probe: {measured}/{total} directions measured, {manualAFailures} Manual A angle failure(s)");
        }
    }
}
