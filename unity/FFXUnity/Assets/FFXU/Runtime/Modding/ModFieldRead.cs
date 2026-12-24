// FFXU (lane B599, mp-field-read): what mod API 59 reads about the field, as plain rules the tests run by hand.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;

namespace FFXU.Modding
{
    /// <summary>
    /// What the player is in the middle of (<c>ffxu.state.scene</c>), as the bits of a multiplayer Pose's state byte:
    /// several can be set at once, none means free to act. Bit 64 (typing) is a chat mod's own and never set here.
    /// </summary>
    public static class ModScene
    {
        public const int Battle = 1, Menu = 2, Cutscene = 4, Dialog = 8, Loading = 16, NoPlayer = 32;

        /// <summary>
        /// The rule. <paramref name="menu"/>: any menu, save screen or results page; <paramref name="messages"/>: the
        /// game's message windows are up; <paramref name="results"/>: they are the battle results page's (a menu, not a
        /// talk). A cutscene is a movie, or a player character without the control and no battle, menu or talk to say why.
        /// A room change does not say why: the desktop mod sends both bits then, and its peers learn no exit from a room
        /// change a script made.
        /// </summary>
        public static int Bits(bool battle, bool menu, bool movie, bool control, bool messages, bool results, bool loading,
            bool hasPlayer)
        {
            bool dialog = messages && !results;
            menu |= results;
            int bits = 0;
            if (battle) bits |= Battle;
            if (menu) bits |= Menu;
            if (dialog) bits |= Dialog;
            if (loading) bits |= Loading;
            if (!hasPlayer) bits |= NoPlayer;
            if (movie || (hasPlayer && !control && !battle && !menu && !dialog)) bits |= Cutscene;
            return bits;
        }

        /// <summary>
        /// The loading bit: a room change asked for or under way, or FFXU's loading screen. Not <c>World.SceneLoading</c>:
        /// the game sets it for characters and assets alone too, several times a second on the battle results page.
        /// </summary>
        public static bool IsLoading(World w, bool screen) => w.MapChange || w.MapLoading || screen;
    }

    /// <summary>
    /// How fast the leader moves over the ground (<c>ffxu.state.leader.speed</c>): the way covered on (x, z) over the last
    /// <see cref="Window"/> seconds of the game's own clock, so it reads the same at any game speed and frame rate, and
    /// is 0 a window after he stops. A jump no walk makes (a room's entrance, a script's placing) starts it again.
    /// </summary>
    public sealed class ModGroundSpeed
    {
        /// <summary>Seconds of game time (six updates at the field's 30 a second).</summary>
        public const double Window = 0.2;
        /// <summary>Units per second above which a step is a jump: a full run is about 57.</summary>
        public const double Jump = 400;
        private const int Size = 16; // steps kept: more than a window has
        private readonly double[] _time = new double[Size], _way = new double[Size]; // the way covered up to each time
        private int _count, _last;
        private float _x, _z;

        public void Reset() => _count = 0;

        /// <summary>Takes the position at game time <paramref name="time"/> and gives the speed now. The same time again
        /// changes nothing; a clock that went back (a load) starts over.</summary>
        public float Step(double time, float x, float z)
        {
            if (_count > 0 && time == _time[_last]) return Now();
            double way = 0;
            if (_count > 0)
            {
                double dt = time - _time[_last], dx = x - _x, dz = z - _z, step = Math.Sqrt(dx * dx + dz * dz);
                if (dt > 0 && step <= Jump * dt) way = _way[_last] + step;
                else _count = 0;
            }
            _x = x; _z = z;
            _last = (_last + 1) % Size;
            _time[_last] = time; _way[_last] = way;
            if (_count < Size) _count++;
            // the oldest one kept is the last at or before the window's start
            while (_count > 2 && _time[At(_count - 2)] <= time - Window + 1e-6) _count--;
            return Now();
        }

        /// <summary>The index of the step <paramref name="back"/> before the last.</summary>
        private int At(int back) => (_last - back + Size) % Size;

        private float Now()
        {
            if (_count < 2) return 0;
            int first = At(_count - 1);
            return (float)((_way[_last] - _way[first]) / (_time[_last] - _time[first]));
        }
    }

    /// <summary>One character of the field, as <c>ffxu.field.actors()</c> gives it.</summary>
    public struct ModActor
    {
        public int Slot, Id;
        public string Model;
        public float X, Y, Z, Yaw, Frame;
        public uint Motion;
        public bool Hidden, Player;
    }

    /// <summary>What the runtime answers <c>ffxu.field.actors()</c> with.</summary>
    public interface IModFieldActors
    {
        /// <summary>Fills <paramref name="into"/> (emptied first) with the field's characters now; nothing outside a field.</summary>
        void FieldActors(System.Collections.Generic.List<ModActor> into);
    }

    /// <summary>The characters of a snapshot as mods see them.</summary>
    public static class ModFieldActors
    {
        /// <summary>The most characters one call gives.</summary>
        public const int Max = 64;
        /// <summary>The hide byte's bits that mean hidden: by an event (1), by an effect (2), by a battle (0x10). The
        /// rest are the distance cull's, which is this player's camera and nobody else's.</summary>
        private const int HideBits = 0x13;
        /// <summary>The fade under which nothing is seen.</summary>
        private const float ShownAlpha = 0.02f;

        /// <summary>The party's models, monsters and people (kinds 0 to 2; no weapons, objects or aeons), in the game's
        /// order, the first <see cref="Max"/>, and the player's own always among them. Only in a field room: the battle
        /// flag falls when the battle is decided, with the battle's own level and places still there through its results
        /// page.</summary>
        public static void Read(Snapshot? s, System.Collections.Generic.List<ModActor> into)
        {
            into.Clear();
            if (s == null || s.World.Battle || s.World.MapChange || s.World.MapLoading || !SceneHold.FieldRoom(s.World.Level)) return;
            foreach (var a in s.Actors)
            {
                if (a.Kind > 2 || !ModLeader.Placed(a)) continue;
                if (into.Count >= Max)
                {
                    if (!a.Player) continue;
                    into.RemoveAt(Max - 1); // a crowd must not push the player's own out
                }
                into.Add(new ModActor
                {
                    Slot = a.Slot, Id = a.Id, Model = a.Model ?? "", X = a.Position.x, Y = a.Position.y, Z = a.Position.z,
                    Yaw = FFXU.Runtime.Cameras.CameraMath.WrapRadians(a.Yaw), Motion = a.Motion, Frame = a.MotionFrame,
                    Hidden = (a.Hidden & HideBits) != 0 || a.Alpha < ShownAlpha, Player = a.Player,
                });
            }
        }
    }

    /// <summary>The player's character out of a snapshot (<c>ffxu.state.leader</c>).</summary>
    public static class ModLeader
    {
        /// <summary>The Pose's top gait; the game's full run is about 37.7.</summary>
        public const float MaxGait = 200;

        /// <summary>The Pose's gait from the game's motion speed: -1 when it is not known, else 0 to 200.</summary>
        public static float Gait(float speed) =>
            float.IsNaN(speed) || speed == -1 ? -1 : speed <= 0 ? 0 : speed >= MaxGait ? MaxGait : speed;

        /// <summary>
        /// The number the multiplayer mods know a character by: 1 to 8 for the party's (in either of a character's two
        /// models), the game's own model id for the six guests that can be one, 0 for any other model.
        /// </summary>
        public static int AvatarKey(string? model, int id)
        {
            int party = WalkModel.PartyCharacter(model);
            if (party != 0) return party;
            switch (id)
            {
                case 0x20EE: // Jecht
                case 0x20FA: // Braska
                case 0x20F8: // Yunalesca
                case 0x2101: // Cid
                case 0x211B: // Kinoc
                case 0x20AF: // Botta
                    return id;
                default: return 0;
            }
        }

        /// <summary>A place and a facing that are numbers. Peers refuse a Pose without them, so such a character is
        /// nobody, as in the desktop mod.</summary>
        internal static bool Placed(Actor a) => Finite(a.Position.x) && Finite(a.Position.y) && Finite(a.Position.z) && Finite(a.Yaw);

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>Each frame: a held game (the Esc menu, a pause) sends no update that would bring the speed down, and
        /// who stands still for that long does not run at his last speed.</summary>
        public static void Hold(ModState state)
        {
            if (state.Paused) state.LeaderSpeed = 0;
        }

        /// <summary>Fills the state's leader from the snapshot. <paramref name="motionSpeed"/> is the game's own
        /// (<c>FfxGame.PlayerGait</c>, -1 unknown).</summary>
        public static void Read(ModState state, Snapshot s, float motionSpeed, ModGroundSpeed speed)
        {
            state.HasLeader = false;
            foreach (var a in s.Actors)
            {
                if (!a.Player || !Placed(a)) continue;
                if (state.LeaderSlot != a.Slot || state.LeaderRoom != s.World.Map) speed.Reset(); // another body, another place
                state.LeaderSlot = a.Slot;
                state.LeaderRoom = s.World.Map;
                state.HasLeader = true;
                state.LeaderX = a.Position.x; state.LeaderY = a.Position.y; state.LeaderZ = a.Position.z;
                state.LeaderYaw = FFXU.Runtime.Cameras.CameraMath.WrapRadians(a.Yaw);
                float moving = speed.Step(s.GameTime, a.Position.x, a.Position.z); // also while held: the way goes on after it
                state.LeaderSpeed = state.Paused ? 0 : moving;
                state.LeaderGait = Gait(motionSpeed);
                state.LeaderMotion = a.Motion;
                state.LeaderModel = a.Model;
                state.LeaderKey = AvatarKey(a.Model, a.Id);
                return;
            }
            speed.Reset();
        }
    }
}
