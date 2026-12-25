// FFXU (lane mp-scene-actors): characters of the field room lent to a mod, posed by it and given back, and the player's
// own character hidden (native/include/ffx_unity_core.h, ffxu_scene_actor*).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>What an <see cref="ActorPose"/> gives beside the place (<c>FFXU_POSE_*</c>).</summary>
    [Flags]
    public enum ActorPoseFlags : uint
    {
        /// <summary>Neither <see cref="Hide"/> nor <see cref="Show"/>: seen or not as its script has it.</summary>
        None = 0,
        Hide = 1,
        Show = 2,
        Frame = 4,
        /// <summary>Only the part of the motion from <see cref="ActorPose.ClipStart"/> to <see cref="ActorPose.ClipEnd"/>
        /// plays.</summary>
        Clip = 8,
        Loops = 16,
        Gait = 32,
    }

    /// <summary>One pose of a lent character: <c>ffxu_actor_pose</c> (48 bytes), in the game's own coordinates.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ActorPose
    {
        public uint Slot;
        public float X, Y, Z;
        /// <summary>Radians.</summary>
        public float Yaw;
        /// <summary><c>character &lt;&lt; 16 | number</c>; 0 keeps the one it has.</summary>
        public uint Motion;
        /// <summary>8.8 fixed; the part's end is one past its last value.</summary>
        public int Frame, ClipStart, ClipEnd;
        /// <summary>Rounds left, 0 for ever. After the last one it stands on the last whole frame.</summary>
        public int Loops;
        /// <summary>Its own stand, walk or run for this motion speed, where the motion is 0 or not loaded.</summary>
        public float Gait;
        public ActorPoseFlags Flags;
    }

    /// <summary>How a loan stands (<c>FFXU_SCENE_ACTOR_*</c>).</summary>
    [Flags]
    public enum SceneActorFlags : uint
    {
        None = 0,
        /// <summary>The game's thread has it; until then it is asked for.</summary>
        Held = 1,
        Posed = 2,
        /// <summary>The motion last asked for is not loaded in this room.</summary>
        NoMotion = 4,
    }

    /// <summary>One lent character: <c>ffxu_scene_actor</c> (12 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SceneActor
    {
        public uint Slot, Key;
        public SceneActorFlags Flags;
    }

    /// <summary>Why everything went back without being asked (<c>FFXU_SCENE_END_*</c>).</summary>
    public enum SceneActorsEnd : uint
    {
        None = 0,
        RoomChange = 1,
        Battle = 2,
        /// <summary>The player lost the control: a scene, a talk, a game menu.</summary>
        Control = 3,
        NoField = 4,
        /// <summary>10 seconds without a call from this side.</summary>
        Silence = 5,
    }

    /// <summary>The player's own character (<c>FFXU_SCENE_LEADER_*</c>).</summary>
    [Flags]
    public enum SceneLeaderFlags : uint
    {
        None = 0,
        /// <summary>He is to be hidden.</summary>
        Asked = 1,
        /// <summary>He is hidden now, and the game itself would show him.</summary>
        ByUs = 2,
    }

    /// <summary>Where things stand: <c>ffxu_scene_actors</c> (16 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SceneActorsState
    {
        public uint Count;
        public SceneLeaderFlags Leader;
        public SceneActorsEnd Ended;
        /// <summary>How often everything went back by itself.</summary>
        public uint Ends;

        /// <summary>A mod wants the player's own character hidden.</summary>
        public readonly bool LeaderHidden => (Leader & SceneLeaderFlags.Asked) != 0;
        /// <summary>He is not drawn, and only because of that: the game would show him.</summary>
        public readonly bool LeaderHiddenByUs => (Leader & SceneLeaderFlags.ByUs) != 0;
    }

    /// <summary>
    /// The characters of the room the game lends (<see cref="FfxGame"/>; the tests have their own). Refusals are the
    /// reason, null is done. Everything goes back by itself at a room change, a battle, when the player loses the control,
    /// and after 10 seconds without a call.
    /// </summary>
    public interface ISceneActors
    {
        /// <summary>Asks for the character in <paramref name="slot"/> (<c>Actor.Slot</c>), whose model number must be
        /// <paramref name="key"/> (<c>Actor.Id</c>).</summary>
        string? Borrow(int slot, int key);
        /// <summary>The pose it has from the next world tick on, until the next pose.</summary>
        string? Pose(in ActorPose pose);
        string? Release(int slot);
        /// <summary>Every character back; with <paramref name="leader"/> the player's own is seen again too.</summary>
        void ReleaseAll(bool leader);
        /// <summary>The player's own character is not drawn, but still walks. Showing him is never refused.</summary>
        string? HideLeader(bool on);
        /// <summary>Says this side is still there. No allocation.</summary>
        void Beat();
        /// <summary>The state, and the lent characters into <paramref name="rows"/> as far as they fit. No allocation.</summary>
        SceneActorsState Read(SceneActor[]? rows);
    }

    public sealed partial class FfxGame : ISceneActors
    {
        /// <summary>The most characters lent at once, and the highest slot.</summary>
        public const int MostSceneActors = 48, HighestSceneSlot = 127;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actor_borrow(IntPtr g, uint slot, uint key);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actor_pose(IntPtr g, in ActorPose pose);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actor_release(IntPtr g, uint slot);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actors_release_all(IntPtr g, int leader);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_leader_hide(IntPtr g, int on);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actors_beat(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_scene_actors_state(IntPtr g, out SceneActorsState state, [Out] SceneActor[]? rows, uint max);

        private bool _noSceneActors;
        private const string NoSceneActors = "this FFXU's native library cannot lend characters";

        /// <summary>Why no call can be made at all, or null.</summary>
        private string? SceneActorsMissing => _game == IntPtr.Zero ? "the game is not running" : _noSceneActors ? NoSceneActors : null;

        /// <summary>The player's own character is not drawn now, and only because a mod hides him (API 69): the game itself
        /// would show him. No allocation.</summary>
        public bool IsLeaderHiddenByMod => ((ISceneActors)this).Read(null).LeaderHiddenByUs;

        private string? SceneAnswer(int done) => done != 0 ? null : LastError;

        private string NoSceneActorsHere() { _noSceneActors = true; return NoSceneActors; }

        string? ISceneActors.Borrow(int slot, int key)
        {
            if (SceneActorsMissing is { } why) return why;
            try { return SceneAnswer(ffxu_scene_actor_borrow(_game, unchecked((uint)slot), unchecked((uint)key))); }
            catch (EntryPointNotFoundException) { return NoSceneActorsHere(); }
        }

        string? ISceneActors.Pose(in ActorPose pose)
        {
            if (SceneActorsMissing is { } why) return why;
            try { return SceneAnswer(ffxu_scene_actor_pose(_game, in pose)); }
            catch (EntryPointNotFoundException) { return NoSceneActorsHere(); }
        }

        string? ISceneActors.Release(int slot)
        {
            if (SceneActorsMissing is { } why) return why;
            try { return SceneAnswer(ffxu_scene_actor_release(_game, unchecked((uint)slot))); }
            catch (EntryPointNotFoundException) { return NoSceneActorsHere(); }
        }

        void ISceneActors.ReleaseAll(bool leader)
        {
            if (SceneActorsMissing != null) return;
            try { ffxu_scene_actors_release_all(_game, leader ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noSceneActors = true; }
        }

        string? ISceneActors.HideLeader(bool on)
        {
            if (SceneActorsMissing is { } why) return on ? why : null;
            try { return SceneAnswer(ffxu_scene_leader_hide(_game, on ? 1 : 0)); }
            catch (EntryPointNotFoundException) { NoSceneActorsHere(); return on ? NoSceneActors : null; }
        }

        void ISceneActors.Beat()
        {
            if (SceneActorsMissing != null) return;
            try { ffxu_scene_actors_beat(_game); }
            catch (EntryPointNotFoundException) { _noSceneActors = true; }
        }

        SceneActorsState ISceneActors.Read(SceneActor[]? rows)
        {
            if (SceneActorsMissing != null) return default;
            try { return ffxu_scene_actors_state(_game, out var state, rows, (uint)(rows?.Length ?? 0)) != 0 ? state : default; }
            catch (EntryPointNotFoundException) { _noSceneActors = true; return default; }
        }
    }
}
