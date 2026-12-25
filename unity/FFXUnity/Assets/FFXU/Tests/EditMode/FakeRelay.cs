// FFXU (lane B604, mp-plugin): the relay's side of the wire for the multiplayer mod's tests, written from the relay's
// protocol document and apart from the mod's own Lua codec: a mistake in one does not hide in the other. No socket.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// A frame of the multiplayer mod, each of its handlers in a round of its own. Each has a budget of its own, and
    /// <see cref="ModBudget.Steps"/> tells of the last call only: fired together, all but the last would go unseen.
    /// </summary>
    internal static class ModFrames
    {
        /// <summary>The least any handler may leave of its free steps: a tenth.</summary>
        internal const long Most = ModBudget.FreeSteps * 9 / 10;

        /// <summary>Fires the frame; answers what the first handler took (main.lua's, the core). The others are held to <see cref="Most"/>.</summary>
        internal static long Fire(ModHost host, ModHost.Mod mod, double seconds = 0.016)
        {
            ref var all = ref mod.Handlers[(int)ModEvent.Frame];
            if (all == null || all.Count < 2) { host.Fire(ModEvent.Frame, seconds); return mod.Budget.Steps; }
            var list = all.ToArray();
            long core = 0;
            try
            {
                for (int i = 0; i < list.Length && mod.Running; i++)
                {
                    all = new List<DynValue> { list[i] };
                    host.Fire(ModEvent.Frame, seconds);
                    if (i == 0) core = mod.Budget.Steps;
                    else Assert.That(mod.Budget.Steps, Is.LessThan(Most), "the steps of frame handler " + i);
                }
            }
            finally { all = new List<DynValue>(list); }
            return core;
        }
    }

    internal static class FakeRelay
    {
        /// <summary>One member of a room as the relay writes it.</summary>
        internal struct Member
        {
            public uint Id, Color;
            public string Name;
            public byte Ready, Role, Spectator;
            public ushort Ping;
            public Member(uint id, string name, uint color = 0x4FC3F7FF, byte spectator = 0)
            { Id = id; Name = name; Color = color; Ready = 0; Role = 0; Spectator = spectator; Ping = 0xFFFF; }
        }

        /// <summary>A frame body: its type, then what <paramref name="fields"/> writes (little-endian, packed).</summary>
        public static byte[] Body(byte type, Action<BinaryWriter> fields = null)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) { w.Write(type); fields?.Invoke(w); }
            return stream.ToArray();
        }

        public static void Str(BinaryWriter w, string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            w.Write((ushort)b.Length);
            w.Write(b);
        }

        public static void Blob(BinaryWriter w, byte[] b) { w.Write((uint)b.Length); w.Write(b); }

        private static void Write(BinaryWriter w, Member m)
        {
            w.Write(m.Id); Str(w, m.Name); w.Write(m.Color); w.Write(m.Ready); w.Write(m.Role); w.Write(m.Spectator); w.Write(m.Ping);
        }

        public static byte[] RoomList(params (string Code, string Name, byte Mode, byte Players, byte Max, bool Locked)[] rooms) =>
            Body(0x82, w =>
            {
                w.Write((ushort)rooms.Length);
                foreach (var r in rooms)
                { Str(w, r.Code); Str(w, r.Name); w.Write(r.Mode); w.Write(r.Players); w.Write(r.Max); w.Write((byte)(r.Locked ? 1 : 0)); }
            });

        public static byte[] RoomJoined(string code, string name, byte mode, byte max, uint host, uint you, string settings, params Member[] members) =>
            Body(0x83, w =>
            {
                Str(w, code); Str(w, name); w.Write(mode); w.Write(max); w.Write(host); w.Write(you);
                Blob(w, Encoding.UTF8.GetBytes(settings));
                w.Write((byte)members.Length);
                foreach (var m in members) Write(w, m);
            });

        public static byte[] MemberJoined(Member m) => Body(0x84, w => Write(w, m));
        public static byte[] MemberLeft(uint id, byte reason) => Body(0x85, w => { w.Write(id); w.Write(reason); });
        public static byte[] MemberUpdated(Member m) => Body(0x86, w => Write(w, m));
        public static byte[] HostChanged(uint host) => Body(0x87, w => w.Write(host));
        public static byte[] RoomUpdated(byte mode, string settings) =>
            Body(0x88, w => { w.Write(mode); Blob(w, Encoding.UTF8.GetBytes(settings)); });
        public static byte[] Relayed(uint from, byte channel, byte flags, ulong seq, byte[] payload) =>
            Body(0x89, w => { w.Write(from); w.Write(channel); w.Write(flags); w.Write(seq); w.Write(1000 + seq); Blob(w, payload); });
        public static byte[] Error(ushort code, string message) => Body(0x8B, w => { w.Write(code); Str(w, message); });
        public static byte[] RoomLeft(byte reason) => Body(0x8C, w => w.Write(reason));
        public static byte[] ReplayDone(ulong seq) => Body(0x8D, w => w.Write(seq));

        public static byte[] CreateRoom(string name, string password, byte mode, byte max, string settings) =>
            Body(0x03, w => { Str(w, name); Str(w, password); w.Write(mode); w.Write(max); Blob(w, Encoding.UTF8.GetBytes(settings)); });
        public static byte[] JoinRoom(string code, string password, bool spectator) =>
            Body(0x04, w => { Str(w, code); Str(w, password); w.Write((byte)(spectator ? 1 : 0)); });
        public static byte[] Relay(byte channel, uint target, byte flags, byte[] payload) =>
            Body(0x06, w => { w.Write(channel); w.Write(target); w.Write(flags); Blob(w, payload); });

        /// <summary>A body as a Lua byte string: one character a byte.</summary>
        public static string Text(byte[] body)
        {
            var chars = new char[body.Length];
            for (int i = 0; i < chars.Length; i++) chars[i] = (char)body[i];
            return new string(chars);
        }

        public static byte[] FromHex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
            return b;
        }

        public static string Hex(byte[] body)
        {
            var b = new StringBuilder(body.Length * 2);
            foreach (byte x in body) b.Append(x.ToString("x2"));
            return b.ToString();
        }

        public static string Hex(string bytes)
        {
            var b = new StringBuilder(bytes.Length * 2);
            foreach (char x in bytes) b.Append(((int)x).ToString("x2"));
            return b.ToString();
        }
    }
}
