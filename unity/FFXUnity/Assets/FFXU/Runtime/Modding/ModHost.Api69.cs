// FFXU (lane mp-scene-actors): mod API 69: characters of the field room a mod borrows, poses and gives back, and the
// player's own character hidden (ffxu.field.borrow_actor and its kin). What a multiplayer mod needs to show a friend's
// scene, and to walk as somebody of the room. The rules are the native side's (scene_actors.rs): a mod names a slot and
// the model it expects there, never an address. Here: one mod at a time, and everything back when that mod ends, however
// it ends. Should this side fall silent, the native one gives everything back after 10 seconds.
#nullable enable
using System;
using FFXU.Interop;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>API 69: the running game's side; null without one.</summary>
    public interface IModSceneActors
    {
        ISceneActors? SceneActors { get; }
    }

    public sealed partial class ModHost
    {
        private const string BorrowFn = FieldFn + ".borrow_actor", PoseFn = FieldFn + ".pose_actor", HideFn = FieldFn + ".set_leader_hidden";
        private const string NoGameForActors = "the game is not running";

        public sealed partial class Mod
        {
            /// <summary>Why the game last took everything back from this mod by itself; null while it holds something.</summary>
            internal string? ActorsEnded;
        }

        /// <summary>The one mod that holds characters or hides the leader.</summary>
        private Mod? _actorsOwner;
        private readonly SceneActor[] _sceneRows = new SceneActor[FfxGame.MostSceneActors];

        private ISceneActors? SceneActorsNow => (_services as IModSceneActors)?.SceneActors;

        /// <summary>Adds API 69's calls to the <c>ffxu.field</c> table before it is sealed.</summary>
        private void Api69Field(Mod m, Table field)
        {
            field.Set("borrow_actor", DynValue.NewCallback((c, a) => BorrowActorCall(m, a), "borrow_actor"));
            field.Set("pose_actor", DynValue.NewCallback((c, a) => PoseActorCall(m, a), "pose_actor"));
            field.Set("release_actor", DynValue.NewCallback((c, a) => ReleaseActorCall(m, a), "release_actor"));
            field.Set("release_all_actors", DynValue.NewCallback((c, a) => ReleaseAllActorsCall(m), "release_all_actors"));
            field.Set("set_leader_hidden", DynValue.NewCallback((c, a) => SetLeaderHiddenCall(m, a), "set_leader_hidden"));
            field.Set("borrowed_actors", DynValue.NewCallback((c, a) => BorrowedActorsCall(m), "borrowed_actors"));
        }

        /// <summary>A stopped mod's characters go back and the leader is seen again.</summary>
        private void StopApi69(Mod m)
        {
            m.ActorsEnded = null;
            if (ReferenceEquals(_actorsOwner, m)) EndSceneActors(null);
        }

        private void EndSceneActors(string? why)
        {
            if (_actorsOwner is { } owner) owner.ActorsEnded = why;
            _actorsOwner = null;
            SceneActorsNow?.ReleaseAll(true);
        }

        /// <summary>
        /// Each frame, also while the game is paused: tells the game that this side still wants what is lent, and gives it
        /// all back where there is no field. Nothing at all while no mod holds anything.
        /// </summary>
        public void PollSceneActors()
        {
            if (_actorsOwner == null) return;
            if (NoActorsHere() is { } end)
            {
                EndSceneActors(end.Name);
                return;
            }
            if (SceneActorsNow is not { } game) { _actorsOwner = null; return; }
            var state = game.Read(null);
            if (state.Count != 0 || state.LeaderHidden != 0) { game.Beat(); return; }
            _actorsOwner.ActorsEnded = ActorsEndName(state.Ended);
            _actorsOwner = null;
        }

        private static string? ActorsEndName(SceneActorsEnd end) => end switch
        {
            SceneActorsEnd.RoomChange => "room_change",
            SceneActorsEnd.Battle => "battle",
            SceneActorsEnd.Control => "control",
            SceneActorsEnd.NoField => "no_field",
            SceneActorsEnd.Silence => "silence",
            _ => null,
        };

        /// <summary>Where nothing can be lent, as this side sees it: the reason for a refusal and the name of the end.</summary>
        private (string Why, string Name)? NoActorsHere()
        {
            int bits = _state.SceneBits;
            if (bits < 0) return ("no field room is loaded", "no_field");
            if ((bits & ModScene.Battle) != 0) return ("not in a battle", "battle");
            if ((bits & ModScene.Loading) != 0) return ("the room is changing", "room_change");
            return null;
        }

        /// <summary>Why <paramref name="m"/> cannot ask for something new now, or null.</summary>
        private string? ActorsRefused(Mod m, out ISceneActors? game)
        {
            game = SceneActorsNow;
            if (game == null) return NoGameForActors;
            return NoActorsHere()?.Why ?? ActorsTaken(m);
        }

        private string? ActorsTaken(Mod m) =>
            _actorsOwner is { } owner && !ReferenceEquals(owner, m) ? $"the field's characters are borrowed by {owner.Name}" : null;

        /// <summary>Whether <paramref name="m"/> holds something; frees the ownership when the last thing went back.</summary>
        private void ActorsHeld(Mod m, ISceneActors game)
        {
            var state = game.Read(null);
            bool any = state.Count != 0 || state.LeaderHidden != 0;
            if (any) { _actorsOwner = m; m.ActorsEnded = null; }
            else if (ReferenceEquals(_actorsOwner, m)) _actorsOwner = null;
        }

        /// <summary><c>borrow_actor(slot, id)</c>: true, or false and why.</summary>
        private DynValue BorrowActorCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            double slot = WholeActorNumber(a, 0, "borrow_actor", "slot"), key = WholeActorNumber(a, 1, "borrow_actor", "id");
            if (!(slot >= 0 && slot <= FfxGame.HighestSceneSlot)) return Answer(ActorSlotRange);
            if (!(key >= 1 && key <= ushort.MaxValue)) return Answer("the model key must be 1 to 65535, the id of ffxu.field.actors()");
            string? why = ActorsRefused(m, out var game);
            if (why != null) return Answer(why);
            if (game!.Read(null).Count >= FfxGame.MostSceneActors)
                return Answer($"at most {FfxGame.MostSceneActors} characters can be borrowed at once");
            why = game.Borrow((int)slot, (int)key);
            if (why == null) ActorsHeld(m, game);
            return Answer(why);
        }

        private static readonly string ActorSlotRange = $"the slot must be 0 to {FfxGame.HighestSceneSlot}";

        /// <summary><c>release_actor(slot)</c>: true, or false and why.</summary>
        private DynValue ReleaseActorCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            double slot = WholeActorNumber(a, 0, "release_actor", "slot");
            if (!(slot >= 0 && slot <= FfxGame.HighestSceneSlot)) return Answer(ActorSlotRange);
            string? why = NotLentTo(m, (int)slot, out var game);
            if (why != null) return Answer(why);
            why = game!.Release((int)slot);
            ActorsHeld(m, game);
            return Answer(why);
        }

        /// <summary><c>release_all_actors()</c>: this mod's characters back; the leader stays as he is. Always true.</summary>
        private DynValue ReleaseAllActorsCall(Mod m)
        {
            m.Budget.Charge(8);
            if (ReferenceEquals(_actorsOwner, m) && SceneActorsNow is { } game)
            {
                game.ReleaseAll(false);
                ActorsHeld(m, game);
            }
            return DynValue.True;
        }

        /// <summary><c>set_leader_hidden(hidden)</c>: true, or false and why. Showing him is never refused.</summary>
        private DynValue SetLeaderHiddenCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            if (a.Count < 1 || a[0].Type != DataType.Boolean) throw new ScriptRuntimeException(HideFn + ": 'hidden' must be true or false");
            if (!a[0].Boolean)
            {
                if (ReferenceEquals(_actorsOwner, m) && SceneActorsNow is { } shown)
                {
                    shown.HideLeader(false);
                    ActorsHeld(m, shown);
                }
                return DynValue.True;
            }
            string? why = ActorsRefused(m, out var game);
            if (why != null) return Answer(why);
            why = game!.HideLeader(true);
            if (why == null) ActorsHeld(m, game);
            return Answer(why);
        }

        private string? NotLentTo(Mod m, int slot, out ISceneActors? game)
        {
            game = SceneActorsNow;
            if (game == null) return NoGameForActors;
            return ActorsTaken(m) ?? (_actorsOwner == null ? $"slot {slot} is not borrowed" : null);
        }

        /// <summary><c>pose_actor(slot, { x, y, z, yaw, ... })</c>: true, or false and why (the last pose holds).</summary>
        private DynValue PoseActorCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(24);
            double slot = WholeActorNumber(a, 0, "pose_actor", "slot");
            if (a.Count < 2 || a[1].Type != DataType.Table)
                throw new ScriptRuntimeException(PoseFn + ": a table is expected: pose_actor(slot, { x = 0, y = 0, z = 0, yaw = 0 })");
            string? why = ReadActorPose(Behind(a[1].Table), out var pose);
            if (!(slot >= 0 && slot <= FfxGame.HighestSceneSlot)) return Answer(ActorSlotRange);
            if (NotLentTo(m, (int)slot, out var game) is { } not) return Answer(not);
            if (why != null) return Answer(why);
            pose.Slot = (uint)slot;
            return Answer(game!.Pose(in pose));
        }

        /// <summary>The farthest place on each axis, the largest angle and gait, and the longest clip in frames.</summary>
        private const double MostPlace = 1e5, MostYaw = 4 * Math.PI, MostGait = 200, MostFrame = 1e6;

        /// <summary>Reads a pose: null, or what is out of range. A field of the wrong type throws.</summary>
        private static string? ReadActorPose(Table t, out ActorPose pose)
        {
            pose = default;
            double x = ActorNumber(t, "x")!.Value, y = ActorNumber(t, "y")!.Value, z = ActorNumber(t, "z")!.Value, yaw = ActorNumber(t, "yaw")!.Value;
            double? motion = ActorNumber(t, "motion", false), frame = ActorNumber(t, "frame", false), loops = ActorNumber(t, "loops", false);
            double? start = ActorNumber(t, "clip_start", false), end = ActorNumber(t, "clip_end", false), gait = ActorNumber(t, "gait", false);
            var hidden = t.Get("hidden");
            if (!hidden.IsNil() && hidden.Type != DataType.Boolean) throw new ScriptRuntimeException(PoseFn + ": 'hidden' must be true or false");
            if (!Within(x, -MostPlace, MostPlace) || !Within(y, -MostPlace, MostPlace) || !Within(z, -MostPlace, MostPlace)) return "the place is out of range";
            if (!Within(yaw, -MostYaw, MostYaw)) return "yaw is out of range";
            pose.X = (float)x; pose.Y = (float)y; pose.Z = (float)z; pose.Yaw = (float)yaw;
            if (!hidden.IsNil()) pose.Flags |= hidden.Boolean ? ActorPoseFlags.Hide : ActorPoseFlags.Show;
            if (motion is { } id)
            {
                if (!Within(id, 0, uint.MaxValue) || id != Math.Floor(id)) return "motion is out of range";
                pose.Motion = (uint)id;
            }
            if (frame is { } at)
            {
                if (!Within(at, 0, MostFrame)) return "frame is out of range";
                pose.Frame = Fixed8(at);
                pose.Flags |= ActorPoseFlags.Frame;
            }
            if (start.HasValue || end.HasValue)
            {
                if (start is not { } from || end is not { } to) return "the clip is out of range: clip_start and clip_end go together";
                if (!Within(from, 0, MostFrame) || !Within(to, 0, MostFrame) || Fixed8(to) <= Fixed8(from)) return "the clip is out of range";
                pose.ClipStart = Fixed8(from);
                pose.ClipEnd = Fixed8(to);
                pose.Flags |= ActorPoseFlags.Clip;
            }
            if (loops is { } rounds)
            {
                if (!Within(rounds, 0, short.MaxValue) || rounds != Math.Floor(rounds)) return "loops is out of range";
                pose.Loops = (int)rounds;
                pose.Flags |= ActorPoseFlags.Loops;
            }
            // -1 is "not known" (ffxu.state.leader.gait): as if it was not given
            if (gait is { } speed && speed != -1)
            {
                if (!Within(speed, 0, MostGait)) return "gait is out of range";
                pose.Gait = (float)speed;
                pose.Flags |= ActorPoseFlags.Gait;
            }
            return null;
        }

        /// <summary>False for a NaN too.</summary>
        private static bool Within(double v, double least, double most) => v >= least && v <= most;

        /// <summary>Frames as the game counts them, 8.8 fixed.</summary>
        private static int Fixed8(double frames) => (int)Math.Round(frames * 256);

        /// <summary>A number of the pose (a NaN goes on, to be refused); null when it is not given and need not be.</summary>
        private static double? ActorNumber(Table t, string key, bool needed = true)
        {
            var v = t.Get(key);
            if (v.Type == DataType.Number) return v.Number;
            if (v.IsNil() && !needed) return null;
            throw new ScriptRuntimeException($"{PoseFn}: '{key}' must be a number");
        }

        private static double WholeActorNumber(CallbackArguments a, int at, string call, string what)
        {
            if (a.Count > at && a[at].Type == DataType.Number && a[at].Number is var n && !double.IsInfinity(n) && n == Math.Floor(n)) return n;
            throw new ScriptRuntimeException($"{FieldFn}.{call}: '{what}' must be a whole number");
        }

        /// <summary>
        /// <c>borrowed_actors()</c>: a new read-only array of the lent characters, with <c>leader_hidden</c>, <c>mine</c>
        /// (this mod holds them) and <c>ended</c> beside the rows.
        /// </summary>
        private DynValue BorrowedActorsCall(Mod m)
        {
            m.Budget.Charge(ActorsSteps);
            var state = SceneActorsNow is { } game ? game.Read(_sceneRows) : default;
            int count = Math.Min((int)state.Count, _sceneRows.Length);
            m.Budget.Charge((long)count * ActorSteps);
            m.Budget.BeginHost();
            try
            {
                var list = new Table(m.Script);
                for (int i = 0; i < count; i++)
                {
                    var row = _sceneRows[i];
                    var t = new Table(m.Script);
                    t.Set("slot", DynValue.NewNumber(row.Slot));
                    t.Set("id", DynValue.NewNumber(row.Key));
                    t.Set("held", Bool((row.Flags & SceneActorFlags.Held) != 0));
                    t.Set("posed", Bool((row.Flags & SceneActorFlags.Posed) != 0));
                    t.Set("no_motion", Bool((row.Flags & SceneActorFlags.NoMotion) != 0));
                    list.Set(i + 1, ReadOnly(m, t, FieldFn + ".borrowed_actors()[]"));
                }
                list.Set("leader_hidden", Bool(state.LeaderHidden != 0));
                list.Set("mine", Bool(ReferenceEquals(_actorsOwner, m)));
                if (m.ActorsEnded != null) list.Set("ended", DynValue.NewString(m.ActorsEnded));
                return ReadOnly(m, list, FieldFn + ".borrowed_actors()");
            }
            finally { m.Budget.EndHost(); }
        }
    }
}
