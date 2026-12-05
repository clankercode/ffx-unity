#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battle's idle cameras (lane B52, <c>BattleCameras.md</c>): the shots of the formation's idle switch, as the
    /// native side reads them from the game's own script at its frame boundaries ("FXBC",
    /// <c>native/include/ffx_unity_battle_cameras.h</c>). The game shows one of them while it waits for a command; an
    /// action plays its own cameras and brings the shot back. Where each shot puts the camera is learned by the native
    /// side from the live camera while the game waits, so the shot showing can be named without any camera maths.
    /// Nothing is written to the game unless a pick is made, and nothing is read unless something asks for the list
    /// (the toolbar's setting, <see cref="BattleCameraBar"/>, or the trace).
    /// </summary>
    internal sealed class BattleCameras
    {
        internal const int Header = 80, ShotBytes = 24, MaxShots = 16, Bytes = Header + ShotBytes * MaxShots;

        /// <summary>Why there is nothing to pick.</summary>
        internal enum None : byte { List = 0, NoIdleEntry = 1, Malformed = 2, NoSite = 3, OneShot = 4, NoBattle = 5 }

        /// <summary>One camera: the party's default, or the shot an aeon's battle is seen from.</summary>
        internal sealed class Shot
        {
            /// <summary>The id its case tests (an aeon's); null for the default.</summary>
            internal short? Id;
            /// <summary>How many case ids reach it.</summary>
            internal int Ids;
            /// <summary>Its label in the script (a code offset).</summary>
            internal uint Label;
            /// <summary>Where it puts the camera (the game's units), once the native side has seen it show.</summary>
            internal Vector3? Place;
            internal string Name => BattleCameras.NameOf(Id);
            public override string ToString() => Id is { } id
                ? $"id {id.ToString(CultureInfo.InvariantCulture)}{(Ids > 1 ? $" ({Ids.ToString(CultureInfo.InvariantCulture)} case ids)" : "")} label {Label:x}"
                : $"default label {Label:x}";
        }

        /// <summary>
        /// Lane B52: <c>--battle-camera-trace</c> logs each battle's list once and every change of the camera shown.
        /// </summary>
        internal static readonly bool Trace = GameSettings.Flag("battle-camera-trace");

        /// <summary>The aeons by the id the idle switch tests (8-14), as the battle's actor records number them.</summary>
        private static readonly string[] Aeons = { "Valefor", "Ifrit", "Ixion", "Shiva", "Bahamut", "Anima", "Yojimbo" };

        /// <summary>The names of the ids that are no aeon's ("Actor 3"), made once each.</summary>
        private static readonly Dictionary<short, string> Others = new();

        /// <summary>A shot's name, by who it was made for: the party's default, an aeon's, or the id.</summary>
        internal static string NameOf(short? id)
        {
            if (id == null) return "Party";
            int v = id.Value;
            if (v >= 8 && v <= 14) return Aeons[v - 8];
            // the three sisters share their id range; which is which the switch does not say
            if (v >= 15 && v <= 17) return "Magus Sisters";
            return Others.TryGetValue((short)v, out string? name) ? name : Others[(short)v] = "Actor " + v.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>An "FXBC" record was read.</summary>
        internal bool Valid;
        /// <summary>The native side is in a battle.</summary>
        internal bool InBattle;
        /// <summary>Why there is no list (<see cref="None.List"/>: there is one).</summary>
        internal None NoShots;
        /// <summary>The game's own shot: the case the lowest present actor falls into.</summary>
        internal int GameShot;
        /// <summary>FFXU's pick, -1 for the game's own camera (auto).</summary>
        internal int Pick;
        /// <summary>The script carries the pick.</summary>
        internal bool Written;
        /// <summary>The pick is written and waits for the game to be idle before it is shown.</summary>
        internal bool Pending;
        /// <summary>The camera has a move under way.</summary>
        internal bool Moving;
        internal int Worker, Entry;
        internal uint Writes, Restores, Requests, Refused, Slot, Serial, Age;
        /// <summary>The live camera, in the game's units.</summary>
        internal Vector3 Eye, LookAt;
        /// <summary>The battle file's name (<c>bsil07_00</c>).</summary>
        internal string Name = "";
        /// <summary>The shot the live camera stands at now; -1 while another camera shows or its place is not known yet.</summary>
        internal int Showing = -1;
        internal readonly List<Shot> Shots = new();

        /// <summary>Whether there is something to pick.</summary>
        internal bool HasList => Valid && InBattle && NoShots == None.List && Shots.Count >= 2;
        /// <summary>Auto: the game's own camera.</summary>
        internal bool Auto => Pick < 0;

        /// <summary>
        /// Reads an "FXBC" record (version 1); false (and invalid) for anything else or a short buffer. It runs
        /// once an update while the toolbar's setting is on, so it makes nothing on the way: the shots keep their
        /// objects from one read to the next, and the battle's name is decoded again only when it changes.
        /// </summary>
        internal bool Parse(byte[] b, int length)
        {
            Valid = false;
            if (length < Header || b.Length < length || b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'B' || b[3] != (byte)'C') return false;
            if (BitConverter.ToUInt16(b, 4) != 1) return false;
            int count = b[8];
            if (count > MaxShots || length != Header + ShotBytes * count) return false;
            InBattle = b[6] != 0;
            NoShots = (None)b[7];
            GameShot = b[9];
            Pick = (sbyte)b[10];
            Written = b[11] != 0;
            Worker = b[12];
            Pending = b[13] != 0;
            Entry = BitConverter.ToUInt16(b, 14);
            Writes = BitConverter.ToUInt32(b, 16);
            Restores = BitConverter.ToUInt32(b, 20);
            Requests = BitConverter.ToUInt32(b, 24);
            Slot = BitConverter.ToUInt32(b, 28);
            Eye = new Vector3(BitConverter.ToSingle(b, 32), BitConverter.ToSingle(b, 36), BitConverter.ToSingle(b, 40));
            LookAt = new Vector3(BitConverter.ToSingle(b, 44), BitConverter.ToSingle(b, 48), BitConverter.ToSingle(b, 52));
            // the battle's name: decoded when its bytes are not the last read's (a new battle)
            int same = 0;
            while (same < _name.Length && b[56 + same] == _name[same]) same++;
            if (!_named || same < _name.Length)
            {
                Array.Copy(b, 56, _name, 0, _name.Length);
                _named = true;
                Name = Encoding.ASCII.GetString(b, 56, _name.Length);
                int end = Name.IndexOf('\0');
                if (end >= 0) Name = Name.Substring(0, end);
            }
            Serial = BitConverter.ToUInt32(b, 68);
            Age = BitConverter.ToUInt32(b, 72);
            Showing = b[76] == 0xff ? -1 : b[76];
            Refused = b[77];
            Moving = b[78] != 0;
            // the shots are updated in place (a shot's place is learned while the game waits); a list that grew adds
            while (Shots.Count > count) Shots.RemoveAt(Shots.Count - 1);
            for (int k = 0; k < count; k++)
            {
                int o = Header + ShotBytes * k;
                if (k == Shots.Count) Shots.Add(new Shot());
                Shot shot = Shots[k];
                short id = BitConverter.ToInt16(b, o);
                shot.Id = id == short.MinValue ? (short?)null : id;
                shot.Ids = b[o + 2];
                shot.Label = BitConverter.ToUInt32(b, o + 4);
                shot.Place = b[o + 3] == 0 ? (Vector3?)null
                    : new Vector3(BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12), BitConverter.ToSingle(b, o + 16));
            }
            Valid = true;
            return true;
        }

        private readonly byte[] _bytes = new byte[Bytes];
        /// <summary>The battle's name as last read (12 bytes), to decode it again only when it changes.</summary>
        private readonly byte[] _name = new byte[12];
        private bool _named;
        private uint _tracedSerial;
        private int _tracedShowing = -2, _tracedPick = -2, _tracedGame = -2;

        /// <summary>
        /// Once per decoded update: while a battle runs and something asks for the list (<paramref name="wanted"/>: the
        /// toolbar's setting or the trace), reads the native side's newest state; with <c>--battle-camera-trace</c>
        /// logs each battle's list and every change of the camera shown. Outside a battle, or with nobody asking,
        /// nothing is read.
        /// </summary>
        internal void Render(FfxGame? game, Snapshot s, bool wanted)
        {
            if (!s.World.Battle || game == null || !wanted)
            {
                if (Trace && InBattle)
                {
                    Debug.Log("ffx battle cameras: the battle ended: writes " + Writes.ToString(CultureInfo.InvariantCulture)
                        + ", restores " + Restores.ToString(CultureInfo.InvariantCulture) + ", requests " + Requests.ToString(CultureInfo.InvariantCulture));
                    InBattle = false;
                }
                return;
            }
            int n = game.BattleCameras(_bytes);
            if (n >= Header && Parse(_bytes, n) && Trace) TraceChanges(s.Update);
        }

        /// <summary>Logs the battle's list when it first appears and every change of the shot showing.</summary>
        private void TraceChanges(uint update)
        {
            if (Serial != _tracedSerial)
            {
                _tracedSerial = Serial;
                if (NoShots != None.List)
                {
                    Debug.Log($"ffx battle cameras: {Name}: no cameras to pick ({NoShots})");
                    return;
                }
                Debug.Log($"ffx battle cameras: {Name}: {Shots.Count.ToString(CultureInfo.InvariantCulture)} cameras (worker {Worker}, entry {Entry})");
                for (int k = 0; k < Shots.Count; k++) Debug.Log($"ffx battle cameras:   {k + 1}: {Shots[k].Name} ({Shots[k]})");
            }
            if (Showing == _tracedShowing && Pick == _tracedPick && GameShot == _tracedGame) return;
            Debug.Log("ffx battle cameras: showing " + (Showing >= 0 ? (Showing + 1).ToString(CultureInfo.InvariantCulture) : "none")
                + $" (the game's own {(GameShot + 1).ToString(CultureInfo.InvariantCulture)}, pick {Pick.ToString(CultureInfo.InvariantCulture)})"
                + $" eye ({Fmt(Eye.x)}, {Fmt(Eye.y)}, {Fmt(Eye.z)}){(Pending ? " waiting" : "")}{(Moving ? " moving" : "")} update {update}");
            _tracedShowing = Showing;
            _tracedPick = Pick;
            _tracedGame = GameShot;
        }

        private static string Fmt(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>
        /// Asks for shot <paramref name="k"/> (0-based), or for the game's own camera with a negative one. The native
        /// side applies it at its next frame boundary while the state is being read (<see cref="Render"/>); a pick
        /// made with nobody reading gives itself back to the game. A pick out of the list is not asked.
        /// </summary>
        internal bool PickShot(FfxGame? game, int k) =>
            game != null && (k < 0 || (HasList && k < Shots.Count)) && game.BattleCameraPick(k);
    }
}
