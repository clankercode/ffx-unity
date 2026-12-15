// FFXU (lane B172, anim-clip-overrides): mod API version 6: ffxu.anim (a pack's clips for the game's motions, the rig
// and sockets read-only), the motion on battlers and party members, and the motion event (spec 2026-12-07 §4.6).
using System;
using System.Collections.Generic;
using System.IO;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>What <c>ffxu.anim.override</c> asks for, checked by the host before the runtime sees it.</summary>
    public struct ModClipRequest
    {
        /// <summary>The motion's character (<c>"c001"</c>) and number.</summary>
        public string Model;
        public int Number;
        /// <summary>The clip file, a full path inside the mod's folder (contained, no links), at most
        /// <see cref="ModHost.MaxClipBytes"/>.</summary>
        public string Path;
        /// <summary>The cross-fade in game frames (0: the game's own blend).</summary>
        public int Blend;
        /// <summary>null: every track of the clip.</summary>
        public string[] Mask;
        /// <summary>null: the clip's own loop flag.</summary>
        public bool? Loop;
    }

    /// <summary>A socket's frame as <c>ffxu.anim.socket</c> answers it (world space, game units).</summary>
    public struct ModSocket
    {
        public float X, Y, Z, Qx, Qy, Qz, Qw;
    }

    public sealed partial class ModHost
    {
        /// <summary>The most clip overrides one mod registers, and the largest clip file it may name.</summary>
        public const int MaxClipOverrides = 64;
        public const long MaxClipBytes = 4L << 20;

        public sealed partial class Mod
        {
            internal readonly List<int> ClipIds = new List<int>();
        }

        /// <summary>Adds API 6 (<c>ffxu.anim</c>) to an API 6+ mod's sandbox before <c>ffxu</c> is locked.</summary>
        private void Api6(Mod m, Table ffxu)
        {
            var anim = new Table(m.Script);
            anim.Set("override", DynValue.NewCallback((c, a) => AnimOverride(m, a), "override"));
            anim.Set("clear", DynValue.NewCallback((c, a) => AnimClear(m, a), "clear"));
            anim.Set("rig", DynValue.NewCallback((c, a) => AnimRig(m, a), "rig"));
            anim.Set("socket", DynValue.NewCallback((c, a) => AnimSocket(m, a), "socket"));
            ffxu.Set("anim", ReadOnly(m, anim, "ffxu.anim"));
        }

        /// <summary>A stopped or reloading mod's registrations go first (a live reload starts from none).</summary>
        private void StopApi6(Mod m)
        {
            m.PushedPartyMotion.Clear();
            m.PushedBattlerMotion.Clear();
            if (m.ClipIds.Count == 0) return;
            _services.ClearClipOverrides(m.Id);
            m.ClipIds.Clear();
        }

        private DynValue AnimOverride(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(256);
            var motion = a[0];
            string model;
            int number;
            if (motion.Type == DataType.String)
            {
                if (!ParseMotionKey(motion.String, out model, out number, out string why)) return Refuse(m, "override", why);
            }
            else if (motion.Type == DataType.Number)
            {
                double whole = motion.Number;
                if (double.IsNaN(whole) || whole < 0 || whole > uint.MaxValue || whole != Math.Floor(whole))
                    return Refuse(m, "override", "motion must be 'model:number' such as 'c001:0x1040' or a whole Actor.Motion");
                uint id = (uint)whole;
                model = ModelOfCharacter(id >> 16);
                number = (int)(id & 0xffff);
                if (model.Length == 0) return Refuse(m, "override", $"motion 0x{id:x8} names no character");
            }
            else return Refuse(m, "override", "motion must be 'model:number' such as 'c001:0x1040' or a number");

            if (a[1].Type != DataType.Table) return Refuse(m, "override", "the second argument must be a table { asset = ... }");
            var req = new ModClipRequest { Model = model, Number = number };
            string asset = null;
            foreach (var pair in a[1].Table.Pairs)
            {
                if (pair.Key.Type != DataType.String) return Refuse(m, "override", "option keys must be strings");
                var v = pair.Value;
                switch (pair.Key.String)
                {
                    case "asset":
                        if (v.Type != DataType.String) return Refuse(m, "override", "asset must be a path in the mod's folder");
                        asset = v.String;
                        break;
                    case "blend":
                        if (v.Type != DataType.Number || double.IsNaN(v.Number) || v.Number < 0 || v.Number > 240 || v.Number != Math.Floor(v.Number))
                            return Refuse(m, "override", "blend must be a whole number of game frames 0..240");
                        req.Blend = (int)v.Number;
                        break;
                    case "loop":
                        if (v.Type != DataType.Boolean) return Refuse(m, "override", "loop must be true or false");
                        req.Loop = v.Boolean;
                        break;
                    case "mask":
                        if (v.Type != DataType.Table) return Refuse(m, "override", "mask must be a list of bone names");
                        var names = new List<string>();
                        foreach (var item in v.Table.Values)
                        {
                            if (item.Type != DataType.String || item.String.Length == 0 || item.String.Length > 64)
                                return Refuse(m, "override", "mask must be a list of bone names");
                            if (names.Count >= 64) return Refuse(m, "override", "mask names 64 bones at most");
                            names.Add(item.String);
                        }
                        req.Mask = names.ToArray();
                        break;
                    default:
                        return Refuse(m, "override", $"unknown option '{pair.Key.String}' (asset, blend, mask, loop)");
                }
            }
            if (asset == null) return Refuse(m, "override", "asset is missing");
            string rel = NormalizeSafeRelative(asset, 200, lowercase: false, allowLeadingSlash: false);
            if (rel == null) return Refuse(m, "override", $"{asset}: the asset must be a relative path inside the mod's folder");
            string full = Path.Combine(m.Folder, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return Refuse(m, "override", $"{rel} is missing");
            if (!IsInsideFolder(m.Folder, full) || IsLink(m.Folder, full)) return Refuse(m, "override", $"{rel}: points outside the mod's folder");
            if (!RegularFile(full, out long size)) return Refuse(m, "override", $"{rel} is not a regular file");
            if (size > MaxClipBytes) return Refuse(m, "override", $"{rel} is over {MaxClipBytes >> 20} MiB");
            if (m.ClipIds.Count >= MaxClipOverrides) return Refuse(m, "override", $"a mod registers {MaxClipOverrides} clip overrides at most");
            req.Path = full;
            m.Budget.Charge(Math.Min(1 << 20, size / 16));
            int got = _services.RegisterClipOverride(m.Id, req, out string error);
            if (got <= 0) return Refuse(m, "override", error ?? "refused");
            if (!m.ClipIds.Contains(got)) m.ClipIds.Add(got);
            return DynValue.NewNumber(got);
        }

        /// <summary>A refused registration: logged and shown over the game (the mod keeps running) and answered as
        /// <c>nil, why</c>.</summary>
        private DynValue Refuse(Mod m, string what, string why)
        {
            string text = $"ffxu.anim.{what}: {why}";
            _services.Log(m.Id, text, true);
            Toast(m, FitToast($"Mod {m.Name}", text, bold: true), true, Clip($"Mod {m.Name}: {text}", ToastLength));
            return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
        }

        private DynValue AnimClear(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(16);
            var v = a[0];
            if (v.Type != DataType.Number || v.Number != Math.Floor(v.Number) || v.Number <= 0 || v.Number > int.MaxValue) return DynValue.False;
            int id = (int)v.Number;
            if (!m.ClipIds.Remove(id)) return DynValue.False;
            return DynValue.NewBoolean(_services.ClearClipOverride(m.Id, id));
        }

        private DynValue AnimRig(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(512);
            string model = a.AsType(0, "rig", DataType.String).String.Trim().ToLowerInvariant();
            if (!ValidModel(model)) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"'{model}' is not a model name such as c001"));
            if (!_services.ReadRig(model, out var bones, out var sockets, out string kind, out string error))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(error ?? $"{model} has no rig map"));
            var t = new Table(m.Script);
            t.Set("model", DynValue.NewString(model));
            t.Set("kind", DynValue.NewString(kind ?? ""));
            var b = new Table(m.Script);
            for (int i = 0; i < bones.Count; i++) b.Set(i + 1, DynValue.NewString(bones[i]));
            var s = new Table(m.Script);
            for (int i = 0; i < sockets.Count; i++) s.Set(i + 1, DynValue.NewString(sockets[i]));
            t.Set("bones", ReadOnly(m, b, "ffxu.anim.rig.bones"));
            t.Set("sockets", ReadOnly(m, s, "ffxu.anim.rig.sockets"));
            return ReadOnly(m, t, "ffxu.anim.rig");
        }

        private DynValue AnimSocket(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(64);
            double raw = a.AsType(0, "socket", DataType.Number).Number;
            string name = a.AsType(1, "socket", DataType.String).String;
            if (double.IsNaN(raw) || raw < 0 || raw > ushort.MaxValue || raw != Math.Floor(raw))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("slot must be a whole number 0..65535"));
            if (name.Length == 0 || name.Length > 32) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("socket name such as 'Hand.R'"));
            if (!_services.ReadSocket((int)raw, name, out var f, out string error))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(error ?? $"no socket '{name}' on slot {(int)raw}"));
            var t = new Table(m.Script);
            t.Set("x", DynValue.NewNumber(f.X)); t.Set("y", DynValue.NewNumber(f.Y)); t.Set("z", DynValue.NewNumber(f.Z));
            t.Set("qx", DynValue.NewNumber(f.Qx)); t.Set("qy", DynValue.NewNumber(f.Qy));
            t.Set("qz", DynValue.NewNumber(f.Qz)); t.Set("qw", DynValue.NewNumber(f.Qw));
            return ReadOnly(m, t, "ffxu.anim.socket");
        }

        /// <summary>The motion fields of a party member or battler (API 6): nil when no drawn character stands for it.
        /// Each field is written only when it changed (a <c>Table.Set</c> makes new values, B91's 0 B rule); the frame,
        /// which moves every update, is not stored at all but read on demand (<see cref="MotionFrameIndex"/>).</summary>
        private static void Motion(Table t, in ModMotion now, in ModMotion was, bool all)
        {
            if (all || now.Has != was.Has || now.Slot != was.Slot)
                t.Set("slot", now.Has ? DynValue.NewNumber(now.Slot) : DynValue.Nil);
            if (all || now.Has != was.Has || now.Motion != was.Motion)
                t.Set("motion", now.Has ? DynValue.NewNumber(now.Motion) : DynValue.Nil);
            if (all || now.Has != was.Has || Math.Round(now.Speed, 3) != Math.Round(was.Speed, 3))
                t.Set("motion_speed", now.Has ? DynValue.NewNumber(Math.Round(now.Speed, 3)) : DynValue.Nil);
            if (all || now.Has != was.Has || now.Done != was.Done)
                t.Set("motion_done", now.Has ? (now.Done ? DynValue.True : DynValue.False) : DynValue.Nil);
        }

        /// <summary>Gives a party member's or battler's data table a metatable whose <c>__index</c> answers
        /// <c>motion_frame</c> from <see cref="ModState"/> as it reads now (one number made per read, none per update).
        /// The read-only view in front of the table reads through to it, so <c>p.motion_frame</c> lands here.</summary>
        private void MotionFrameIndex(Mod m, Table data, bool battler, int index)
        {
            if (m.Manifest.Api < 6) return;
            var meta = new Table(m.Script);
            meta.Set("__index", DynValue.NewCallback((c, a) =>
            {
                if (a.Count < 2 || a[1].Type != DataType.String || a[1].String != "motion_frame") return DynValue.Nil;
                var list = battler ? _state.BattlerMotion : _state.PartyMotion;
                if (index >= list.Count || !list[index].Has) return DynValue.Nil;
                return DynValue.NewNumber(Math.Round(list[index].Frame, 3));
            }, "motion_frame"));
            data.MetaTable = meta;
        }

        /// <summary>The motion fields onto the mod's party and battler tables, only where they changed.</summary>
        private void PushMotions(Mod m, bool all)
        {
            var s = _state;
            for (int i = 0; i < m.Members.Count && i < s.PartyMotion.Count; i++)
            {
                var now = s.PartyMotion[i];
                bool fresh = all;
                while (m.PushedPartyMotion.Count <= i)
                {
                    m.PushedPartyMotion.Add(default);
                    fresh = true;
                    MotionFrameIndex(m, m.Members[m.PushedPartyMotion.Count - 1], false, m.PushedPartyMotion.Count - 1);
                }
                Motion(m.Members[i], now, m.PushedPartyMotion[i], fresh);
                m.PushedPartyMotion[i] = now;
            }
            if (m.PushedPartyMotion.Count > m.Members.Count) m.PushedPartyMotion.RemoveRange(m.Members.Count, m.PushedPartyMotion.Count - m.Members.Count);
            for (int i = 0; i < m.BattlerTables.Count && i < s.BattlerMotion.Count; i++)
            {
                var now = s.BattlerMotion[i];
                bool fresh = all;
                while (m.PushedBattlerMotion.Count <= i)
                {
                    m.PushedBattlerMotion.Add(default);
                    fresh = true;
                    MotionFrameIndex(m, m.BattlerTables[m.PushedBattlerMotion.Count - 1], true, m.PushedBattlerMotion.Count - 1);
                }
                Motion(m.BattlerTables[i], now, m.PushedBattlerMotion[i], fresh);
                m.PushedBattlerMotion[i] = now;
            }
            if (m.PushedBattlerMotion.Count > m.BattlerTables.Count)
                m.PushedBattlerMotion.RemoveRange(m.BattlerTables.Count, m.PushedBattlerMotion.Count - m.BattlerTables.Count);
        }

        public sealed partial class Mod
        {
            internal readonly List<ModMotion> PushedPartyMotion = new List<ModMotion>();
            internal readonly List<ModMotion> PushedBattlerMotion = new List<ModMotion>();
        }

        /// <summary>Whether <paramref name="path"/> or a folder between it and the mod's folder is a link (refused even
        /// when it points back inside).</summary>
        /// <summary>
        /// A regular file and its size. <c>File.Exists</c> says yes to a named pipe and its length reads 0, so one in a mod's
        /// folder passed every check, and reading it held the game's thread at the open. The file is opened without blocking
        /// and asked for its size, which only a regular file can give. Where there is no libc to ask (Windows), the managed
        /// checks stand.
        /// </summary>
        public static bool RegularFile(string path, out long size)
        {
            size = 0;
            if (Path.DirectorySeparatorChar != '/')
            {
                try { size = new FileInfo(path).Length; return File.Exists(path); }
                catch (Exception) { return false; }
            }
            try
            {
                int fd = open(path, 0x80000 | 0x800);  // O_RDONLY | O_NONBLOCK | O_CLOEXEC
                if (fd < 0) return false;
                try { size = lseek(fd, 0, 2); return size >= 0; }  // SEEK_END
                finally { close(fd); }
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                try { size = new FileInfo(path).Length; return File.Exists(path); }
                catch (Exception) { return false; }
            }
        }

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern int open(string path, int flags);

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern int close(int fd);

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern long lseek(int fd, long offset, int whence);

        private static bool IsLink(string folder, string path)
        {
            try
            {
                string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string cur = Path.GetFullPath(path);
                while (cur.Length > root.Length)
                {
                    if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0) return true;
                    string parent = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(parent) || parent.Length >= cur.Length) break;
                    cur = parent;
                }
                return false;
            }
            catch (Exception) { return true; }
        }

        /// <summary><c>"c001:0x1040"</c> or <c>"c001:4160"</c> → the motion's character and number.</summary>
        internal static bool ParseMotionKey(string text, out string model, out int number, out string error)
        {
            model = ""; number = 0;
            int colon = text.IndexOf(':');
            if (colon <= 0 || colon == text.Length - 1) { error = "motion must be 'model:number' such as 'c001:0x1040'"; return false; }
            model = text.Substring(0, colon).Trim().ToLowerInvariant();
            if (!ValidModel(model)) { error = $"'{model}' is not a model name such as c001"; return false; }
            string n = text.Substring(colon + 1).Trim();
            bool ok = n.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? uint.TryParse(n.Substring(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint v)
                : uint.TryParse(n, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v);
            if (!ok || v > 0xffff) { error = $"'{n}' is not a motion number 0..0xffff"; return false; }
            number = (int)v;
            error = null;
            return true;
        }

        /// <summary>A character id's model name, as the game names it (<c>ch_create_name</c>: kind letter, three digits).</summary>
        internal static string ModelOfCharacter(uint id)
        {
            if (id == 0 || id > 0xffff) return "";
            int kind = (int)((id >> 12) & 0xf);
            if (kind > 6) return "";
            return "cmnswfk"[kind] + (id & 0xfff).ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        }

        internal static bool ValidModel(string model)
        {
            if (model == null || model.Length != 4 || "cmnswfk".IndexOf(model[0]) < 0) return false;
            for (int i = 1; i < 4; i++) if (model[i] < '0' || model[i] > '9') return false;
            return true;
        }
    }
}
