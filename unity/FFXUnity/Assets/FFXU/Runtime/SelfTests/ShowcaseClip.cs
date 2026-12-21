// FFXU (lane B588, showcase-clips): the showcase capture. One clip of the running game for the announcement video:
// every frame at the window's full size (JPEG quality 97, or PNG), the game's sound as a WAV exactly as long as the
// frames, no developer overlay or toast on screen, and a scripted camera. Dev builds only, and only with its flag: a
// normal launch never runs any of it. Each run records one clip and quits.
//   --selftest-showcase=DIR          where the clip goes: DIR/frames/NNNN.jpg (+ frames.csv), DIR/audio.wav, DIR/clip.txt
//   --showcase-seconds=S             the clip's length (10 without; S x 60 frames)
//   --showcase-quality=Q             JPEG quality (97 without); --showcase-png writes lossless PNGs instead
//   --showcase-pending=N             frames that may be in flight to the encoder before one is skipped (64 without)
//   --showcase-wait=S                after the scene is ready, let it run S seconds before recording (3 without)
//   --showcase-jump=MAP,ENTRANCE     once in the field, jump there first (MAP decimal or 0x..)
//   --showcase-battle=F,G,N          then start that battle (with --party=HEX, eight bytes, to choose who fights)
//   --showcase-auto                  in battle, turn the game's auto-battle on and confirm its turns
//   --showcase-boost=noenc,super     before the battle or walk, the game's boosters: no random encounters (F3) and/or
//                                    supercharge (F2), read back from the game's state; the clip fails if they don't hold
//   --showcase-speed=X               the game's speed for the clip (1 without)
//   --showcase-look=classic|remastered   the look at the start (the player's own without)
//   --showcase-cam=game|free|third|first the camera (game without); free with one of:
//     --showcase-path=T,EX,EY,EZ,TX,TY,TZ[,FOV];...   keys of a path through the eye and the look-at point
//     --showcase-rel                                   the path is relative to the leader's feet at the clip's start
//     --showcase-ease                                  the whole path is eased: still at both ends
//     --showcase-orbit=RADIUS,HEIGHT,YAW0,YAW1[,LOOKUP] an orbit around the leader's feet (or --showcase-centre=X,Y,Z);
//                                    RADIUS auto (or 0) is 1.3 x the game camera's level distance from the leader at
//                                    the start (logged as "room scale" for every clip), so it fits the room's size
//     --showcase-push=FORWARD,UP,RIGHT,TURN[,TILT]    a glide from where the game camera is when the clip starts
//   --showcase-fov=F                 the free camera's vertical field of view
//   --showcase-zoom=Z                the third camera's boom distance (× its zoom-1 boom, 0.45..10; not saved)
//   --showcase-hold                  keep the free camera's hold on the game (a still world; the game runs without)
//   --showcase-realtime              record the game as it runs (movies) instead of the lockstep clock: by default the
//                                    game is held and stepped 30 x speed updates per second of clip, every view drawn at
//                                    the clip's own moment; at 1x the sound is pulled from the mix in step (other
//                                    speeds: a real-time take of the scene right after)
//   --showcase-audio-take            a lockstep clip's sound as a separate real-time take after the frames, as before
//                                    (default at 1x: the clip pulls the game's mix itself, 1/60 s per frame, frame-synced)
//   --showcase-walk=X,Y,S[,MAX]      before the clip, hold the left stick at X,Y (camera-relative, as a pad) for up to
//                                    S seconds or MAX game units (30 without), whichever comes first, to walk the party
//                                    off the save sphere a devsave starts at; a room change on the way fails the clip
//   --showcase-clean                 hide every UI document and canvas too (vistas: no subtitles, minimap or menus)
//   --showcase-at=T:NAME=VALUE;...   timed actions, T seconds into the clip: look=classic|remastered, speed=X,
//                                    key=KEY (a key press, e.g. F7, Escape), tap=0xSCAN (a game key, once the last is
//                                    done), cam=game|free|third|first, mouse=FX,FY (screen fractions, top left 0,0),
//                                    click=FX,FY, stick=X,Y (the left stick; stick=0,0 lets go),
//                                    glide=FX,FY,S (the pointer moves there over S seconds, eased), drag=FX,FY,S
//                                    (the same with the left button held), wheel=N (N notches, one a frame)
//   --showcase-no-pointer            the clip draws its own pointer once the mouse moves (a capture has no OS cursor);
//                                    this leaves it out
// Runs with --mute-pull keep the game's sound when testbox.sh adds --mute. The FAIL/PASS line is the usual
// `ffx selftest:` one; clip.txt says the frames, skipped frames, the longest real gap between frames and the audio.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    internal sealed class ShowcaseClip : MonoBehaviour
    {
        internal const string DirFlag = "selftest-showcase";
        internal static string? Dir => GameSettings.Arg(DirFlag);

        /// <summary>Only a dev build with the flag records: a normal launch never runs any of this.</summary>
        internal static bool WantedFor(string[] args, bool dev) => dev && GameSettings.FindArg(args, DirFlag) is { Length: > 0 };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (WantedFor(Environment.GetCommandLineArgs(), BuildFlavor.IsDev)) new GameObject("Showcase clip").AddComponent<ShowcaseClip>();
        }

        private readonly SelfTestInput _input = new SelfTestInput();
        private readonly List<Behaviour> _hidden = new();
        private string _dir = "";
        private bool _done;
        private double _lastInput;
        private Mouse? _mouse;
        private Vector2 _pointer;
        private bool _buttonDown, _gliding, _glideDown;
        private Vector2 _glideFrom, _glideTo;
        private float _glideT0, _glideLen;
        private int _wheelLeft;
        private Texture2D? _pointerTex;
        private bool? _noPointer;
        private InputSettings.BackgroundBehavior _prevBackground;
        private int _releaseKeysAt = -1, _releaseClickAt = -1;
        private bool _auto;
        /// <summary>The game's speed for the clip's clock (lockstep: 30 × speed updates a second of clip).</summary>
        private double _clipSpeed = 1;
        private bool _holding;
        private bool _stickPassed;
        private int _stickPackets0;
        private Vector3? _stickFrom;
        /// <summary>Lane B588: the room's exit lines (a held stick lets go before one) and how far the leader was from
        /// the nearest when the clip's stick was set.</summary>
        private RoomMap.MapExit[] _exits = Array.Empty<RoomMap.MapExit>();
        private float _stickExit0 = float.PositiveInfinity;
        /// <summary>Lane B588: the clip pulls the game's mix on the main thread (route A); Unity's audio thread plays
        /// silence meanwhile.</summary>
        private bool _pulling;
        private float[] _pullBuf = Array.Empty<float>();
        private double _lastPull = -1, _pullGapMax;
        private int _pullShort, _pullRetries;

        private static void Say(string what) => Debug.Log("ffx showcase: " + what);
        private static double Now => Time.realtimeSinceStartupAsDouble;
        private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private void Start()
        {
            _dir = Path.GetFullPath(Path.IsPathRooted(Dir) ? Dir! : Path.Combine(Paths.Data, Dir!));
            Directory.CreateDirectory(_dir);
            float seconds = GameSettings.Float("showcase-seconds", 10);
            double limit = 420 + seconds * 6 + GameSettings.Float("showcase-wait", 3);
            SelfTestSteps.Start(this, Run(), GameSettings.Int("selftest-timeout", (int)limit), detail => Finish(false, detail));
        }

        private void OnDestroy()
        {
            GameStateView.ClipAlpha = null;
            Time.captureDeltaTime = 0;
            GameAudio.PulledByClip = false;
            if (_holding && GameHost.Instance is { } host) host.HoldPause(this, false);
            GameInput.SyntheticStick = Vector2.zero;
            _input.Dispose();
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; InputSystem.settings.backgroundBehavior = _prevBackground; }
            if (_pointerTex != null) { Destroy(_pointerTex); _pointerTex = null; }
        }

        // ---- getting to the moment -----------------------------------------------------------------------------

        private static bool IsSystemMap(int map) => map is 0x17 or 0x15c or 0x15d;

        /// <summary>The scene is drawn: the room's models are loaded and nothing is changing rooms.</summary>
        private static bool Ready(GameHost host)
        {
            var world = StateView3D.Instance;
            return host.View.Current is { } s && world != null && world.MapLevel == s.World.Level && world.ModelsPending == 0
                && !s.World.MapChange && !s.World.SceneLoading && !IsSystemMap(s.World.Map);
        }

        private IEnumerator WaitFor(Func<bool> done, double seconds, string what)
        {
            double until = Now + seconds;
            while (!done())
            {
                if (Now > until) throw new TimeoutException("waited " + F(seconds) + " s for " + what);
                if (_auto) AutoBattleTick();
                yield return null;
            }
        }

        private static bool TryJump(string text, out int map, out int entrance)
        {
            map = entrance = 0;
            var parts = text.Split(',');
            if (parts.Length != 2) return false;
            var style = NumberStyles.Integer;
            string m = parts[0].Trim();
            if (m.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { style = NumberStyles.HexNumber; m = m.Substring(2); }
            return int.TryParse(m, style, CultureInfo.InvariantCulture, out map)
                && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out entrance);
        }

        private IEnumerator Run()
        {
            yield return WaitFor(() => GameHost.Instance is { Game: not null } h && Ready(h), 180, "the first room");
            var host = GameHost.Instance!;
            var game = host.Game!;

            if (GameSettings.Arg("showcase-jump") is { Length: > 0 } jump)
            {
                if (!TryJump(jump, out int map, out int entrance)) { Finish(false, "--showcase-jump is not MAP,ENTRANCE: " + jump); yield break; }
                double until = Now + 120, retry = 0, field = Now;
                while (host.View.Current is { } s && s.World.Map != map)
                {
                    if (Now > until) { Finish(false, $"the jump to map {map} was refused until the end: {game.LastError}"); yield break; }
                    // a room that opens in a cutscene never gives the control: ask anyway after ten seconds
                    if (Now >= retry && (s.World.PlayerControl || Now - field > 10) && Ready(host))
                    {
                        if (game.RequestMapJump(map, entrance)) { Say($"asked for map {map} entrance {entrance}"); retry = Now + 15; }
                        else retry = Now + 1;
                    }
                    yield return null;
                }
                yield return WaitFor(() => Ready(host), 120, "map " + map);
                Say($"in map {map}");
            }

            if (ShowcaseMath.ParseBoost(GameSettings.Arg("showcase-boost")) is not { } boost)
            { Finish(false, "--showcase-boost is not noenc,super: " + GameSettings.Arg("showcase-boost")); yield break; }
            if (boost != ShowcaseMath.Boost.None)
            {
                // the game's own boosters, read back from its state: a random battle would stall a walking clip, and a
                // staged battle the party loses ends in a game over
                yield return WaitFor(() => host.View.Current is { } s && s.World.PlayerControl && Ready(host), 120, "the control before the boosters");
                int key = 0;
                for (int tries = 0; tries < 12; tries++)
                {
                    var b = host.View.Current!.Boosters;
                    if ((key = ShowcaseMath.BoostKey(boost, b.Encounters, b.Powerup)) == 0) break;
                    SelfTestInput.TapIfIdle(host, key, 3);
                    yield return new WaitForSecondsRealtime(0.6f);
                }
                var now = host.View.Current!.Boosters;
                if (ShowcaseMath.BoostKey(boost, now.Encounters, now.Powerup) != 0)
                { Finish(false, $"the boosters did not switch (encounters {now.Encounters}, supercharge {now.Powerup})"); yield break; }
                Say($"boosters: encounters {now.Encounters}, supercharge {now.Powerup}");
            }

            if (GameSettings.Arg("showcase-battle") is { Length: > 0 } battle)
            {
                var b = battle.Split(',');
                if (b.Length != 3 || !int.TryParse(b[0], out int f) || !int.TryParse(b[1], out int g) || !int.TryParse(b[2], out int n))
                { Finish(false, "--showcase-battle is not F,G,N: " + battle); yield break; }
                yield return WaitFor(() => host.View.Current is { } s && s.World.PlayerControl && Ready(host), 120, "the control before the battle");
                if (GameSettings.Arg("party") is { Length: 16 } party)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                    Say(game.SetBattleParty(bytes) ? "party " + party : "--party not written: " + game.LastError);
                }
                double until = Now + 30;
                while (!game.RequestBattle(f, g, n))
                {
                    if (Now > until) { Finish(false, "the battle was refused: " + game.LastError); yield break; }
                    yield return new WaitForSecondsRealtime(1);
                }
                _auto = GameSettings.Flag("showcase-auto");
                yield return WaitFor(() => host.View.Current is { } s && s.World.Battle && StateView3D.Instance is { ModelsPending: 0 }, 90, "the battle");
                Say($"battle {f},{g},{n} on");
            }

            if (GameSettings.Arg("showcase-look") is { Length: > 0 } look) SetLook(look);
            double speed = GameSettings.Float("showcase-speed", 0);
            if (speed > 0) Say($"speed {F(_clipSpeed = game.SetSpeed(speed))}");

            HideOverlays();
            if (GameSettings.Arg("showcase-walk") is { Length: > 0 } walk)
            {
                if (!ShowcaseMath.Numbers(walk, out var w) || w.Length is < 3 or > 4 || w[2] <= 0 || (w.Length == 4 && w[3] <= 0))
                { Finish(false, "--showcase-walk is not X,Y,S[,MAX]: " + walk); yield break; }
                float maxUnits = w.Length == 4 ? w[3] : ShowcaseMath.WalkMaxDefault;
                // the game must have handed the player control (a devsave fades in first) and the leader must be drawn:
                // a stick before that is ignored, and a position read before it is not the leader's
                yield return WaitFor(() => host.View.Current is { } s && s.World.PlayerControl && Ready(host) && PlayerRoot(host) != null,
                    60, "the control before the walk");
                if (PlayerRoot(host) == null) yield break;
                // a room's holds (the foliage reveal under its cover, the load hold) stop the game's updates for up to a
                // few seconds after control: the walk waits until the game runs, or the stick falls on a held game
                var running = new WarpWait.GameRunning();
                yield return WaitFor(() => running.Step(host), 30, "the room's holds to end and the game to run before the walk");
                if (PlayerRoot(host) == null) yield break;
                int map0 = host.View.Current?.World.Map ?? -1;
                Vector3 before = PlayerRoot(host)!.Value;
                _exits = RoomExits(host);
                float exit0 = ShowcaseMath.NearestExitXZ(_exits, before), exitNow = exit0;
                bool nearExit = false;
                int packets0 = GameInput.SyntheticPadPackets, polls0 = GameInput.Polls, gates = 0;
                long upd0 = host.View.Current?.Update ?? 0u;
                double walkStart = Now;
                float walked = 0;
                bool roomChanged = false;
                GameInput.SyntheticStick = new Vector2(w[0], w[1]);
                while (!ShowcaseMath.WalkStops(walked, maxUnits,
                           ShowcaseMath.WalkElapsed((long)(host.View.Current?.Update ?? 0u) - upd0, Now - walkStart, w[2]), w[2], roomChanged))
                {
                    HideOverlays();
                    yield return null;
                    roomChanged = (host.View.Current?.World.Map ?? -1) != map0;
                    gates |= GameInput.LastPollGates;
                    if (PlayerRoot(host) is { } now)
                    {
                        Vector3 d = now - before; d.y = 0; walked = d.magnitude;
                        exitNow = ShowcaseMath.NearestExitXZ(_exits, now);
                        // stop short of an exit: a walk aimed at a door ends there instead of changing the room
                        if (!roomChanged && ShowcaseMath.StickStopsBeforeExit(exit0, exitNow)) { nearExit = true; break; }
                    }
                }
                GameInput.SyntheticStick = Vector2.zero;
                if (roomChanged) { Finish(false, "--showcase-walk left the room (an exit): walk less or another way"); yield break; }
                if (nearExit)
                    Say(string.Format(CultureInfo.InvariantCulture,
                        "walk stopped {0:F1} units from an exit (started {1:F1} away, {2} exits in the room)", exitNow, exit0, _exits.Length));
                Say(string.Format(CultureInfo.InvariantCulture,
                    "walked {0:F1} units in {1:F2} s (pad packets {2}, polls {3}, gates seen {4}, hold {5}, paused {6}, updates {7})",
                    walked, Now - walkStart, GameInput.SyntheticPadPackets - packets0, GameInput.Polls - polls0, gates,
                    GameInput.HoldAll, game.IsPaused, (long)(host.View.Current?.Update ?? 0u) - upd0));
                if (Now - walkStart >= w[2] * ShowcaseMath.WalkWallCap && walked < maxUnits)
                { Finish(false, "--showcase-walk: the game stopped mid-walk (wall-clock cap " + F(w[2] * ShowcaseMath.WalkWallCap) + " s, walked " + F(walked) + ")"); yield break; }
                if (walked < 1)
                {
                    Finish(false, nearExit ? "--showcase-walk: an exit is ahead within " + F(ShowcaseMath.WalkExitMargin) + " units: walk another way"
                        : "--showcase-walk: the party did not move (the stick never reached the game)");
                    yield break;
                }
            }
            double settle = GameSettings.Float("showcase-wait", 3);
            yield return Settle(settle);

            yield return Record(host);
        }

        private IEnumerator Settle(double seconds)
        {
            double until = Now + seconds;
            while (Now < until)
            {
                if (_auto) AutoBattleTick();
                HideOverlays();
                yield return null;
            }
        }

        // ---- the clip --------------------------------------------------------------------------------------------

        private IEnumerator Record(GameHost host)
        {
            float seconds = GameSettings.Float("showcase-seconds", 10);
            int frames = ShowcaseMath.FrameCount(seconds);
            var actions = ShowcaseMath.ParseTimeline(GameSettings.Arg("showcase-at"));
            if (actions == null) { Finish(false, "--showcase-at is not T:NAME=VALUE;..."); yield break; }
            if (actions.Exists(a => a.Name == "stick")) _exits = RoomExits(host);

            // the camera
            var modes = CameraModes.Instance;
            string camMode = (GameSettings.Arg("showcase-cam") ?? "game").Trim().ToLowerInvariant();
            var path = ShowcaseMath.ParsePath(GameSettings.Arg("showcase-path"));
            var orbit = ShowcaseMath.ParseOrbit(GameSettings.Arg("showcase-orbit"));
            var push = ShowcaseMath.ParsePush(GameSettings.Arg("showcase-push"));
            if (GameSettings.Arg("showcase-path") != null && path == null) { Finish(false, "--showcase-path does not read"); yield break; }
            if (GameSettings.Arg("showcase-orbit") != null && orbit == null) { Finish(false, "--showcase-orbit does not read"); yield break; }
            if (GameSettings.Arg("showcase-push") != null && push == null) { Finish(false, "--showcase-push does not read"); yield break; }
            bool scripted = path != null || orbit != null || push != null;
            if (scripted) camMode = "free";

            var gameCamera = Camera.main != null ? Camera.main : StateView3D.ClassicCamera;
            Vector3 eye0 = gameCamera != null ? gameCamera.transform.position : Vector3.zero;
            Vector3 forward0 = gameCamera != null ? gameCamera.transform.forward : Vector3.forward;
            float fov0 = gameCamera != null ? gameCamera.fieldOfView : 60;
            Vector3 leader = Leader(host);
            Vector3 centre = GameSettings.Arg("showcase-centre") is { Length: > 0 } c && ShowcaseMath.Numbers(c, out var cv) && cv.Length == 3
                ? new Vector3(cv[0], cv[1], cv[2]) : leader;
            Vector3 offset = GameSettings.Flag("showcase-rel") ? leader : Vector3.zero;
            bool ease = GameSettings.Flag("showcase-ease");
            Say(string.Format(CultureInfo.InvariantCulture,
                "start: game camera ({0:F2} {1:F2} {2:F2}) fwd ({3:F3} {4:F3} {5:F3}) fov {6:F1}, leader ({7:F2} {8:F2} {9:F2}), map {10}",
                eye0.x, eye0.y, eye0.z, forward0.x, forward0.y, forward0.z, fov0, leader.x, leader.y, leader.z,
                host.View.Current?.World.Map ?? -1));
            // the room's scale, for every clip's log; an orbit without a radius (0 or auto) takes it from there
            float roomScale = gameCamera != null ? ShowcaseMath.RoomScale(eye0, leader) : float.NaN;
            Say(string.Format(CultureInfo.InvariantCulture, "room scale: game camera {0:F1} units from the leader", roomScale));
            if (orbit is { } given)
            {
                if (ShowcaseMath.OrbitRadiusFor(given, roomScale) is not { } sized)
                { Finish(false, "--showcase-orbit radius auto: the room's scale is not known"); yield break; }
                if (given.Radius <= 0)
                    Say(string.Format(CultureInfo.InvariantCulture, "orbit radius auto: {0:F1} ({1} x room scale)",
                        sized.Radius, ShowcaseMath.AutoOrbitScale));
                orbit = sized;
            }

            if (modes != null && camMode != "game")
            {
                if (!AskCamera(modes, camMode)) { Finish(false, "unknown --showcase-cam " + camMode); yield break; }
                yield return WaitFor(() => modes.Drawn == Mode(camMode), 5, camMode + " camera drawn");
                // the third-person boom's distance for the clip (not saved: the operations row keeps its own)
                if (modes.Drawn == CameraMode.Third && GameSettings.Arg("showcase-zoom") is { } zoomText)
                {
                    if (ShowcaseMath.ParseZoom(zoomText) is not { } zoom) { Finish(false, "--showcase-zoom does not read"); yield break; }
                    modes.Zoom = zoom;
                }
                if (modes.Drawn == CameraMode.Free)
                {
                    if (GameSettings.Arg("showcase-fov") is { Length: > 0 } fovText
                        && float.TryParse(fovText, NumberStyles.Float, CultureInfo.InvariantCulture, out float fov)) modes.SetFreeFovForTest(fov);
                    else modes.SetFreeFovForTest(fov0);
                    // the free camera holds the game in the field: let it run, unless the clip wants it still
                    if (modes.HoldsPause && !GameSettings.Flag("showcase-hold")) modes.PressPauseForTest();
                    // a scripted camera reads no keys, so a clip that walks the party gives the stick back to the game
                    // (the free camera holds all input otherwise: GameInput.HoldAll)
                    if (ShowcaseMath.FreeCamPassesStick(WantedFor(Environment.GetCommandLineArgs(), BuildFlavor.IsDev), scripted,
                            actions.Exists(x => x.Name == "stick")))
                    {
                        GameInput.HoldAll = false;
                        _stickPassed = true;
                    }
                    Place(modes, path, orbit, push, 0, seconds, ease, offset, centre, eye0, forward0);
                    for (int i = 0; i < 3; i++) yield return null;
                }
            }

            string framesDir = Path.Combine(_dir, "frames");
            int quality = Math.Max(1, Math.Min(100, GameSettings.Int("showcase-quality", 97)));
            bool png = GameSettings.Flag("showcase-png");
            var clip = new FrameClip(framesDir, frames, quality, png, Math.Max(4, GameSettings.Int("showcase-pending", 64)));
            SelfTestInput.ApplyFrameCap(ShowcaseMath.Fps);
            var game = host.Game!;
            // Lockstep (the default): the game is held at its frame boundary and stepped exactly as many updates as each
            // video frame's 1/60 s owes, and the views draw the moment the clip's own clock is at, so the clip plays at
            // the game's real pace however slowly the frames are written. --showcase-realtime records the running game
            // as it goes (movies; anything whose picture must match its sound).
            bool lockstep = !GameSettings.Flag("showcase-realtime");
            // --showcase-hold: a still world (the free camera's own hold), so the clock does not move
            bool still = GameSettings.Flag("showcase-hold");
            // Lane B588 (route A): at 1x the clip pulls the game's mix itself, one video frame's share (800 frames at
            // 48 kHz) per captured frame. The native feeder only mixes to keep the queue at its target while something
            // pulls (ffx-host audio.rs `feeder`, `feed_due_to`), and the time-stretch stays out at 1x, so the mixer moves
            // with the frames as the game does: the sound is in step by construction. Unity's audio thread plays silence.
            bool speedActions = actions.Exists(a => a.Name == "speed");
            _pulling = lockstep && ShowcaseMath.PullsInStep(_clipSpeed, still, speedActions, GameSettings.Flag("showcase-audio-take"));
            int rate = GameAudio.SampleRate;
            if (_pulling)
            {
                GameAudio.PulledByClip = true;
                _pullBuf = new float[(rate / ShowcaseMath.Fps + 2) * 2];
                // an audio callback already past the flag finishes first (it would hold the pull's gate)
                for (int i = 0; i < 3; i++) { yield return null; PullFrames(game, rate / ShowcaseMath.Fps, null); }
            }
            if (lockstep)
            {
                host.HoldPause(this, _holding = true);
                double parkUntil = Now + 5;
                while (!game.IsPaused && Now < parkUntil) { yield return null; if (_pulling) PullFrames(game, rate / ShowcaseMath.Fps, null); }
                if (!game.IsPaused) { host.HoldPause(this, _holding = false); GameAudio.PulledByClip = false; Finish(false, "the game would not hold for the lockstep clip: " + game.LastError); yield break; }
                yield return null; // the views take the snapshot the game parked on
                if (_pulling) PullFrames(game, rate / ShowcaseMath.Fps, null);
                GameStateView.ClipAlpha = 1f;
                Time.captureDeltaTime = 1f / ShowcaseMath.Fps;
            }
            else GameAudio.BeginCapture((int)Math.Ceiling(seconds) + 2);
            var end = new WaitForEndOfFrame();
            int next = 0, asked = 0, cap = frames * 3, late = 0;
            double first = -1, last = -1, gapMax = 0, waitMax = 0, owed = 0, dtSum = 0, udtSum = 0;
            long stepped = 0;
            uint firstUpdate = 0, lastUpdate = 0;
            long firstTick = game.SnapshotTick;
            // the pulled mix: the queue's lead (mixed before the clip) is measured now and trimmed after
            List<float>? pulled = null;
            long queued0 = 0, underruns0 = 0;
            if (_pulling)
            {
                var st0 = game.State;
                queued0 = st0.AudioQueued; underruns0 = st0.AudioUnderruns;
                pulled = new List<float>((int)((ShowcaseMath.AudioFramesFor(frames, rate) + queued0 + rate) * 2));
                _pullShort = 0; _pullRetries = 0; _pullGapMax = 0; _lastPull = Now;
            }
            while (clip.Frames < frames && asked < cap)
            {
                // the camera and the actions for this frame, set before it is drawn
                float t = clip.Frames / (float)ShowcaseMath.Fps;
                while (next < actions.Count && actions[next].Seconds <= t) Act(host, modes, actions[next++], clip.Frames);
                // a held stick lets go short of an exit: the leader stops in the room instead of loading the next one
                // (a room change mid-clip stalls its steps and sound, and the take fails)
                if (GameInput.SyntheticStick != Vector2.zero && _exits.Length > 0 && PlayerRoot(host) is { } leaderNow
                    && ShowcaseMath.StickStopsBeforeExit(_stickExit0, ShowcaseMath.NearestExitXZ(_exits, leaderNow)))
                {
                    GameInput.SyntheticStick = Vector2.zero;
                    Say(string.Format(CultureInfo.InvariantCulture, "stick let go at frame {0}, {1:F1} units from an exit (started {2:F1} away)",
                        clip.Frames, ShowcaseMath.NearestExitXZ(_exits, leaderNow), _stickExit0));
                }
                if (_releaseKeysAt >= 0 && clip.Frames >= _releaseKeysAt) { _input.ReleaseKeys(); _releaseKeysAt = -1; }
                if (_releaseClickAt >= 0 && clip.Frames >= _releaseClickAt) { MouseAt(_pointer, false); _releaseClickAt = -1; }
                MovePointer(t);
                if (modes != null && modes.Drawn == CameraMode.Free && scripted)
                    Place(modes, path, orbit, push, t, seconds, ease, offset, centre, eye0, forward0);
                if (lockstep) { GameStateView.ClipAlpha = ShowcaseMath.AlphaFor(owed); host.View.Refresh(game); }
                if (_auto) AutoBattleTick();
                if ((clip.Frames & 15) == 0) HideOverlays();
                CameraNotice.ResetForTest();
                yield return end;
                uint update = host.View.Current?.Update ?? 0;
                int before = clip.Frames;
                clip.Frame(update);
                if (clip.Frames != before) ListEffects(clip.Frames - 1);
                asked++;
                dtSum += Time.deltaTime; udtSum += Time.unscaledDeltaTime;
                double now = Now;
                if (first < 0) { first = now; firstUpdate = update; }
                else gapMax = Math.Max(gapMax, now - last);
                last = now; lastUpdate = update;
                if (!lockstep || clip.Frames == before) continue;
                // the next frame's updates, run now (while this one is read back and written) and waited for here, so
                // every view sees them from the start of the next frame; then this frame's share of the mix, so a block
                // the feeder mixes for it holds those updates' sounds
                if (!still && clip.Frames < frames)
                {
                    owed += ShowcaseMath.UpdatesPerFrame(_clipSpeed);
                    long need = ShowcaseMath.UpdatesFor(owed) - stepped;
                    if (need > 0)
                    {
                        long from = game.SnapshotUpdate;
                        if (!game.Step((uint)need)) { Say("step refused: " + game.LastError); late++; }
                        else
                        {
                            stepped += need;
                            double asked0 = Now, until = asked0 + 5;
                            while (game.SnapshotUpdate < from + need && Now < until) System.Threading.Thread.Sleep(1);
                            waitMax = Math.Max(waitMax, Now - asked0);
                            if (game.SnapshotUpdate < from + need) late++;
                        }
                    }
                }
                if (pulled != null) PullFrames(game, ShowcaseMath.AudioFramesOfFrame(clip.Frames - 1, rate), pulled);
            }
            Time.captureDeltaTime = 0;
            GameStateView.ClipAlpha = null;
            GameInput.SyntheticStick = Vector2.zero;
            if (_stickFrom is { } from0)
            {
                Vector3 moved = (PlayerRoot(host) ?? from0) - from0; moved.y = 0;
                Say(string.Format(CultureInfo.InvariantCulture, "stick: the leader moved {0:F1} units (pad packets {1}, hold {2})",
                    moved.magnitude, GameInput.SyntheticPadPackets - _stickPackets0, GameInput.HoldAll));
            }
            if (_stickPassed && CameraModes.Instance is { Drawn: CameraMode.Free }) GameInput.HoldAll = true;
            float[] audio = Array.Empty<float>();
            int channels = 2;
            long lead = 0, underruns = 0;
            if (pulled != null)
            {
                // the frames the queue held when the clip began (less one update: see PulledLead) are the front of what
                // was pulled; pull as many again past the end, still held, so the trimmed sound is the clip's length
                lead = ShowcaseMath.PulledLead(queued0, rate);
                for (long left = lead; left > 0;)
                {
                    int n = (int)Math.Min(left, rate / ShowcaseMath.Fps);
                    PullFrames(game, n, pulled);
                    left -= n;
                }
                underruns = game.State.AudioUnderruns - underruns0;
                GameAudio.PulledByClip = false;
                audio = pulled.ToArray();
            }
            else if (lockstep)
            {
                // a held game has no sound to record in step with its pictures: the sound is a take of the same scene,
                // as long, run in real time straight after the frames (the camera where the clip ends)
                host.HoldPause(this, _holding = false);
                GameAudio.BeginCapture((int)Math.Ceiling(seconds) + 2);
                double takeUntil = Now + seconds + 0.1;
                while (Now < takeUntil)
                {
                    if (_auto) AutoBattleTick();
                    yield return null;
                }
            }
            if (pulled == null) audio = GameAudio.EndCapture(out channels, out rate);
            long audioFrames = ShowcaseMath.AudioFramesFor(clip.Frames, rate);
            var fitted = pulled != null ? ShowcaseMath.FitFrom(audio, channels, lead, audioFrames) : ShowcaseMath.Fit(audio, channels, audioFrames);
            string wav = Path.Combine(_dir, "audio.wav");
            using (var stream = File.Create(wav)) ShowcaseMath.WriteWav(stream, fitted, channels, rate);
            double peak = 0;
            foreach (float s in audio) peak = Math.Max(peak, Math.Abs(s));

            double drainUntil = Now + 60;
            while (clip.Pending > 0 && Now < drainUntil) yield return null;
            clip.Close();
            foreach (var b in _hidden) if (b != null) b.enabled = true;
            _hidden.Clear();
            Effects.EffectDrawView.HideTurnRing = false;
            UI.BoosterView.ShowcaseHide = false;

            var lines = new[]
            {
                $"frames={clip.Frames} wanted={frames} skipped={clip.Skipped} refused={clip.Refused} pending_left={clip.Pending}",
                $"size={Screen.width}x{Screen.height} quality={(png ? "png" : quality.ToString(CultureInfo.InvariantCulture))}",
                $"real_s={F(last - first)} gap_max_ms={F(gapMax * 1000)} updates={lastUpdate - firstUpdate}",
                $"clock={(lockstep ? "lockstep" : "realtime")} speed={F(_clipSpeed)} stepped={stepped} late={late} "
                    + $"step_wait_max_ms={F(waitMax * 1000)} dt_mean_ms={F(dtSum * 1000 / Math.Max(1, asked))} "
                    + $"unscaled_dt_mean_ms={F(udtSum * 1000 / Math.Max(1, asked))}",
                $"ticks={game.SnapshotTick - firstTick} (the game's world ticks over the clip)",
                pulled != null
                    ? $"audio=pulled in lockstep, frame-synced (lead trimmed {lead} frames = {F(lead * 1000.0 / rate)} ms, queue {queued0})"
                    : $"audio={(lockstep ? "separate real-time take after the frames" : "recorded with the frames")}",
                $"audio_short={_pullShort} audio_retries={_pullRetries} audio_gap_max_ms={F(_pullGapMax * 1000)} underruns={underruns}",
                $"audio_frames={audioFrames} recorded={audio.Length / Math.Max(1, channels)} rate={rate} channels={channels} peak={F(peak)}",
                $"camera={camMode} map={host.View.Current?.World.Map ?? -1}",
            };
            File.WriteAllLines(Path.Combine(_dir, "clip.txt"), lines);
            foreach (var l in lines) Say(l);
            // a clip whose speed changes part-way is judged on what each frame owed at its own speed (shot 18)
            bool paced = !lockstep || still || (speedActions
                ? ShowcaseMath.PaceHoldsOwed(clip.Frames, lastUpdate - firstUpdate, owed)
                : ShowcaseMath.PaceHolds(clip.Frames, lastUpdate - firstUpdate, _clipSpeed));
            if (!paced) Say($"pace: {lastUpdate - firstUpdate} updates over {clip.Frames} frames is not the clip's own length of game time");
            // a pulled clip is only in step if every frame got its whole share and the feeder never fell back to the wall
            // clock (no pull for 250 ms: the native ring goes idle and drops what it holds)
            bool synced = pulled == null || (_pullShort == 0 && _pullGapMax < 0.24 && underruns == 0);
            if (!synced) Say("audio: the pulled mix is not in step (" + lines[6] + ")");
            bool ok = clip.Frames == frames && clip.Refused == 0 && clip.Pending == 0 && late == 0 && paced && synced;
            string why = clip.Frames != frames || clip.Refused != 0 || clip.Pending != 0 ? "short"
                : late != 0 ? "late steps" : !paced ? "off pace" : "audio not in step";
            Finish(ok, ok ? $"showcase clip of {clip.Frames} frames in {_dir}"
                : $"showcase clip {why}: {lines[0]}; {lines[6]}");
        }

        /// <summary>
        /// Lane B588: pulls <paramref name="frames"/> frames of the game's mix on this thread and adds them to
        /// <paramref name="into"/> (or drops them, before the clip). A pull the native ring refuses for a moment (its
        /// lock busy with a push, or the queue back under its prefill after an underrun) is tried again for up to 100 ms;
        /// what is still missing then is silence and counted short.
        /// </summary>
        private void PullFrames(FFXU.Interop.FfxGame game, int frames, List<float>? into)
        {
            double now = Now;
            if (_lastPull >= 0) _pullGapMax = Math.Max(_pullGapMax, now - _lastPull);
            int got = 0;
            double giveUp = now + 0.1;
            while (got < frames)
            {
                int n = game.AudioPull(_pullBuf, frames - got);
                if (into != null) for (int i = 0; i < n * 2; i++) into.Add(_pullBuf[i]);
                got += n;
                if (got >= frames) break;
                if (Now > giveUp)
                {
                    if (into != null) { for (int i = 0; i < (frames - got) * 2; i++) into.Add(0f); _pullShort++; }
                    break;
                }
                _pullRetries++;
                System.Threading.Thread.Sleep(1);
            }
            _lastPull = Now;
        }

        private static CameraMode Mode(string name) => name switch
        {
            "free" => CameraMode.Free,
            "third" => CameraMode.Third,
            "first" => CameraMode.First,
            _ => CameraMode.Game,
        };

        private static bool AskCamera(CameraModes modes, string name)
        {
            if (name is not ("game" or "free" or "third" or "first")) return false;
            modes.Ask(Mode(name));
            return true;
        }

        /// <summary>The current room's exit lines (none when its map data does not read).</summary>
        private static RoomMap.MapExit[] RoomExits(GameHost host)
        {
            if (host.Game == null || host.View.Current is not { } snap) return Array.Empty<RoomMap.MapExit>();
            return RoomMap.MapData.Parse(host.Game.ClassicMapGameData(snap.World.Level), snap.World.Map)?.Exits
                ?? Array.Empty<RoomMap.MapExit>();
        }

        /// <summary>The leader's drawn root, or null while no player actor is drawn (never the camera's guess).</summary>
        private static Vector3? PlayerRoot(GameHost host)
        {
            foreach (var f in host.View.Actors()) if (f.Actor.Player) return f.Root.Origin;
            return null;
        }

        private static Vector3 Leader(GameHost host)
        {
            foreach (var f in host.View.Actors()) if (f.Actor.Player) return f.Root.Origin;
            return CameraModes.Instance?.LeaderPosition ?? Vector3.zero;
        }

        private static void Place(CameraModes modes, List<ShowcaseMath.Key>? path, ShowcaseMath.Orbit? orbit, ShowcaseMath.Push? push,
            float t, float seconds, bool ease, Vector3 offset, Vector3 centre, Vector3 eye0, Vector3 forward0)
        {
            float share = seconds > 0 ? Mathf.Clamp01(t / seconds) : 1;
            if (path != null)
            {
                var k = ShowcaseMath.Sample(path, t, ease, seconds);
                if (k.Fov > 0) modes.SetFreeFovForTest(k.Fov);
                modes.PlaceFreeForTest(k.Eye + offset, k.Target + offset);
            }
            else if (orbit is { } o)
            {
                var (eye, target) = ShowcaseMath.OrbitAt(o, centre, share);
                modes.PlaceFreeForTest(eye, target);
            }
            else if (push is { } p)
            {
                var (eye, forward) = ShowcaseMath.PushAt(p, eye0, forward0, share);
                modes.PlaceFreeForTest(eye, eye + forward * 10f);
            }
        }

        // ---- timed actions ---------------------------------------------------------------------------------------

        private void SetLook(string look)
        {
            bool classic = look.Trim().Equals("classic", StringComparison.OrdinalIgnoreCase);
            Say(LiveLook.Set(classic, "showcase") ? "look " + (classic ? "classic" : "remastered") : "the look is pinned: " + look);
        }

        private void Act(GameHost host, CameraModes? modes, ShowcaseMath.Action a, int frame)
        {
            Say($"frame {frame}: {a.Name}={a.Value}");
            switch (a.Name)
            {
                case "look": SetLook(a.Value); break;
                case "speed":
                    if (double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && x > 0 && host.Game != null)
                        _clipSpeed = host.Game.SetSpeed(x);
                    break;
                case "key":
                    if (Enum.TryParse(a.Value, true, out Key key)) { _input.Press(key); _releaseKeysAt = frame + 6; }
                    else Say("no key " + a.Value);
                    break;
                case "tap":
                    string scanText = a.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? a.Value.Substring(2) : a.Value;
                    if (int.TryParse(scanText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int scan))
                        SelfTestInput.TapIfIdle(host, scan);
                    break;
                case "cam":
                    if (modes != null && !AskCamera(modes, a.Value.Trim().ToLowerInvariant())) Say("no camera " + a.Value);
                    break;
                case "mouse":
                case "click":
                    if (ShowcaseMath.Numbers(a.Value, out var v) && v.Length == 2)
                    {
                        // screen fractions from the top left; the input system's screen space starts at the bottom left
                        var at = new Vector2(v[0] * Screen.width, (1 - v[1]) * Screen.height);
                        MouseAt(at, false);
                        if (a.Name == "click") { MouseAt(at, true); _releaseClickAt = frame + 3; }
                    }
                    break;
                case "glide":
                case "drag":
                    // glide=FX,FY,S: the pointer moves there over S seconds, eased (drag: with the button held)
                    if (ShowcaseMath.Numbers(a.Value, out var g) && g.Length == 3)
                    {
                        var to = new Vector2(g[0] * Screen.width, (1 - g[1]) * Screen.height);
                        if (_mouse == null) MouseAt(to, false);
                        _glideFrom = _pointer; _glideTo = to; _glideT0 = a.Seconds; _glideLen = Math.Max(0f, g[2]);
                        _glideDown = a.Name == "drag"; _gliding = true;
                        if (_glideDown) MouseAt(_pointer, true);
                    }
                    break;
                case "wheel":
                    // wheel=N: N notches (positive away from you), one a frame from now
                    if (int.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int notches))
                    {
                        if (_mouse == null) MouseAt(new Vector2(Screen.width / 2f, Screen.height / 2f), false);
                        _wheelLeft = notches;
                    }
                    break;
                case "stick":
                    if (ShowcaseMath.Numbers(a.Value, out var st) && st.Length == 2) GameInput.SyntheticStick = new Vector2(st[0], st[1]);
                    _stickPackets0 = GameInput.SyntheticPadPackets;
                    _stickFrom = PlayerRoot(host);
                    _stickExit0 = _stickFrom is { } stickAt ? ShowcaseMath.NearestExitXZ(_exits, stickAt) : float.PositiveInfinity;
                    Say($"stick: hold {GameInput.HoldAll}, control {host.View.Current?.World.PlayerControl}, scene hold {SceneHold.Holds}");
                    break;
                default: Say("no action " + a.Name); break;
            }
        }

        private void MouseAt(Vector2 at, bool down, float scroll = 0)
        {
            if (_mouse == null)
            {
                _prevBackground = InputSystem.settings.backgroundBehavior;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>("ShowcaseMouse");
                _pointer = at;
            }
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState
            {
                position = at, delta = at - _pointer, buttons = (ushort)(down ? 1 : 0), scroll = new Vector2(0, scroll),
            });
            _pointer = at;
            _buttonDown = down;
        }

        /// <summary>This frame's share of a glide or drag (and its release at the end) and of a wheel turn.</summary>
        private void MovePointer(float t)
        {
            if (_gliding)
            {
                bool done = t >= _glideT0 + _glideLen;
                MouseAt(ShowcaseMath.GlideAt(_glideFrom, _glideTo, _glideT0, _glideLen, t), _glideDown && !done);
                if (done) _gliding = false;
            }
            if (_wheelLeft != 0)
            {
                int step = Math.Sign(_wheelLeft);
                MouseAt(_pointer, _buttonDown, step); // a notch reads ±1 here (GameInput scales non-Windows wheels by 120)
                _wheelLeft -= step;
            }
        }

        /// <summary>Lane B588: a screen capture has no OS cursor, so once a clip moves the mouse it draws its own
        /// pointer over everything (IMGUI draws before the end of the frame the capture reads). Off with
        /// <c>--showcase-no-pointer</c>.</summary>
        private void OnGUI()
        {
            if (_mouse == null || Event.current.type != EventType.Repaint) return;
            _noPointer ??= GameSettings.Flag("showcase-no-pointer");
            if (_noPointer.Value) return;
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 1080f * 30f), 16, 96);
            if (_pointerTex == null || _pointerTex.width != size)
            {
                if (_pointerTex != null) Destroy(_pointerTex);
                _pointerTex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                // rows from the top in the pixels, rows from the bottom in a texture
                var px = ShowcaseMath.PointerPixels(size);
                var flipped = new Color32[px.Length];
                for (int y = 0; y < size; y++) Array.Copy(px, y * size, flipped, (size - 1 - y) * size, size);
                _pointerTex.SetPixels32(flipped);
                _pointerTex.Apply(false, true);
            }
            GUI.depth = -10000;
            // the input system's y runs up from the bottom; GUI's runs down from the top
            GUI.DrawTexture(new Rect(_pointer.x, Screen.height - _pointer.y, size, size), _pointerTex);
        }

        /// <summary>The game's auto-battle on (F4), then its turns confirmed, at most every 0.6 s (FrameTelemetrySelfTest's).</summary>
        private void AutoBattleTick()
        {
            if (GameHost.Instance is not { } host || host.View.Current is not { } s || !s.World.Battle) return;
            double now = Now;
            if (now - _lastInput < 0.6) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e);
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        // --showcase-fx-list=F,F,...: at those clip frames, every effect draw the frame holds (its effect id, owner word,
        // key, texture and box on the screen), so a game mark seen in a frame can be named
        private static readonly HashSet<int> FxListFrames = ParseFrames(GameSettings.Arg("showcase-fx-list"));

        private static HashSet<int> ParseFrames(string? text)
        {
            var set = new HashSet<int>();
            foreach (string part in (text ?? "").Split(','))
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) set.Add(f);
            return set;
        }

        private static void ListEffects(int frame)
        {
            if (!FxListFrames.Contains(frame) || Effects.EffectsRuntime.Instance?.Draw is not { } draw) return;
            var camera = StateView3D.ClassicCamera;
            var text = new System.Text.StringBuilder($"ffx showcase: effects at frame {frame}, capture {draw.Capture.Update}:");
            for (int i = 0; i < draw.Capture.Draws.Count; i++)
            {
                var d = draw.Capture.Draws[i];
                int visible = d.VisibleVertices;
                if (visible == 0) continue;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, near = float.MaxValue;
                float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
                var uvs = draw.Capture.Uvs;
                for (int k = d.First; k < d.First + visible && k < draw.Capture.Positions.Length; k++)
                {
                    if (camera != null)
                    {
                        var p = camera.WorldToViewportPoint(draw.Capture.Positions[k]);
                        x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, 1 - p.y); y1 = Mathf.Max(y1, 1 - p.y);
                        near = Mathf.Min(near, p.z);
                    }
                    if (uvs != null && k < uvs.Length)
                    {
                        u0 = Mathf.Min(u0, uvs[k].x); u1 = Mathf.Max(u1, uvs[k].x); v0 = Mathf.Min(v0, uvs[k].y); v1 = Mathf.Max(v1, uvs[k].y);
                    }
                }
                text.Append($"\n  draw {i} id {draw.IdOf(i) ?? "-"} owner {draw.FxOwner(i):x} key {d.Key:x} pass {d.Pass} verts {visible} "
                    + $"flags {d.Flags:x} tex {d.Texture} x {x0:F2}..{x1:F2} y {y0:F2}..{y1:F2} depth {near:F0} "
                    + $"uv {u0:F4}..{u1:F4},{v0:F4}..{v1:F4} tech {d.Technique} blend {d.BlendAt} rgba "
                    + (draw.Capture.Colours is { } cs && d.First < cs.Length ? ColorUtility.ToHtmlStringRGBA(cs[d.First]) : "-"));
            }
            Debug.Log(text.ToString());
        }

        // ---- what a showcase frame never shows ------------------------------------------------------------------

        private void HideOverlays()
        {
            Hide<StateOverlay>();
            Hide<FpsOverlay>();
            UI.BoosterView.ShowcaseHide = true; // the boosters a clip turns on are a capture aid, never in frame
            if (GameSettings.Flag("showcase-clean"))
            {
                Hide<UIDocument>();
                Hide<Canvas>();
                Effects.EffectDrawView.HideTurnRing = true; // follow-up (e): the battle's turn ring is a marker
            }
            ShowcaseMath.HideOverlays(UI.Ui.Instance != null ? UI.Ui.Instance.OverlayRoot : null);
            CameraNotice.ResetForTest();
        }

        private void Hide<T>() where T : Behaviour
        {
            foreach (var b in FindObjectsByType<T>(FindObjectsSortMode.None))
                if (b.enabled) { b.enabled = false; _hidden.Add(b); }
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            Effects.EffectDrawView.HideTurnRing = false;
            UI.BoosterView.ShowcaseHide = false;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
