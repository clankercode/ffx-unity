// FFXU (lane B400, completionist): mod API 49 — ffxu.progress, the read-only completion state of the save, and the
// NavMap's selected destination. The reads are host work: a call charges the mod's budget only for the ask itself and
// never allocates while the save (or the NavMap cursor) has not changed — the very same read-only tables come back
// until the save's fingerprint moves or the cursor lands on another row.
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>Lane B400 (API 49): what a mod reads of the save's completion state and the NavMap's selection.</summary>
    public interface IModProgress
    {
        /// <summary>
        /// Fills <paramref name="record"/> (at least <see cref="ModHost.CompletionRecordBytes"/> bytes) with the
        /// save's completion record. True when a save was read, false without a game or with no save mapped.
        /// </summary>
        bool ReadCompletion(byte[] record);
        /// <summary>
        /// Fills <paramref name="nav"/> (at least <see cref="ModHost.CompletionNavMapBytes"/> bytes) with the NavMap's
        /// selected destination. True while the NavMap runs and its variables were read.
        /// </summary>
        bool ReadNavMap(byte[] nav);
    }

    public sealed partial class ModHost
    {
        /// <summary>Lane B400: byte size of the native completion record (ffxu_completion_record; FfxGame.CompletionRecordBytes).</summary>
        public const int CompletionRecordBytes = 224;
        /// <summary>Lane B400: byte size of the native NavMap selection (ffxu_completion_navmap; FfxGame.CompletionNavMapBytes).</summary>
        public const int CompletionNavMapBytes = 20;

        private const string ProgressFn = "ffxu.progress";

        // Record byte offsets (repr(C); asserted by the native tests). Every field is relative to g_SaveData.
        private const int OffFingerprint = 8;
        private const int OffPrimersMask = 16;
        private const int OffPrimersCount = 20;
        private const int OffCelestialMirror = 21;
        private const int OffCelestialAcquired = 22;
        private const int OffCelestialHalf = 23;
        private const int OffCelestialFull = 24;
        private const int OffOptionalAeons = 25;
        private const int OffPenance = 26;
        private const int OffCloisterChests = 27;
        private const int OffCactuar = 28;
        private const int OffChocoboClears = 29;
        private const int OffAirshipFound = 30;
        private const int OffJechtFlags = 32;
        private const int OffJechtTaken = 34;
        private const int OffDarkAeons = 36;
        private const int OffLightning = 44;
        private const int OffChocoboRecords = 50;
        private const int OffCaptures = 62;
        private const int OffStory = 218;
        private const int OffBlitzLeagueWins = 220;
        private const int CapturesSlots = 139;

        /// <summary>Lane B400: the NavMap destination ids (hi/hiku2100's list) and their region keys. Index = id; 0 is
        /// no destination. Same keys as the native <c>region_of_dest</c>.</summary>
        private static readonly string[] DestRegion =
        {
            "", "baaj", "besaid", "kilika", "luca", "miihen", "mushroom", "moonflow", "guadosalam", "thunder",
            "macalania", "bikanel", "", "calm", "gagazet", "zanarkand", "bevelle", "omega", "bevelle",
            "besaid", "besaid", "mushroom", "besaid", "miihen", "mushroom", "bikanel", "",
        };

        /// <summary>Lane B400: each Al Bhed Primer's region (primers.md; III rides the Kilika ferry, XXVI the Cavern).</summary>
        private static readonly string[] PrimerRegions =
        {
            "besaid", "kilika", "kilika", "luca", "luca", "luca", "miihen", "miihen", "miihen",
            "mushroom", "mushroom", "djose", "moonflow", "moonflow", "guadosalam", "macalania", "macalania",
            "thunder", "thunder", "bikanel", "bikanel", "bevelle", "calm", "gagazet", "gagazet", "calm",
        };

        private static readonly bool[] PrimerMissable =
        {
            false, false, false, true, false, false, false, false, false,
            false, false, false, false, false, true, false, false, false,
            false, false, true, true, false, false, false, false,
        };

        private static readonly (string Id, string Region)[] Celestials =
        {
            ("tidus", "zanarkand"), ("yuna", "kilika"), ("rikku", "bikanel"), ("kimahri", "gagazet"),
            ("auron", "miihen"), ("lulu", "guadosalam"), ("wakka", "luca"),
        };

        // The nine placed spheres in jecht_spheres.rs PLACED order, then the story tenth (Baaj).
        private static readonly (string Region, bool Story)[] JechtMembers =
        {
            ("besaid", false), ("thunder", false), ("moonflow", false), ("miihen", false), ("luca", false),
            ("kilika", false), ("gagazet", false), ("macalania", false), ("mushroom", false), ("baaj", true),
        };

        private static readonly (string Id, string Region)[] Aeons =
        {
            ("valefor", "besaid"), ("ifrit", "kilika"), ("ixion", "djose"), ("shiva", "macalania"),
            ("bahamut", "bevelle"), ("anima", "baaj"), ("yojimbo", "calm"), ("magus_sisters", "calm"),
        };

        private static readonly (string Id, string Region)[] DarkAeons =
        {
            ("valefor", "besaid"), ("ifrit", "bikanel"), ("ixion", "thunder"), ("shiva", "gagazet"),
            ("bahamut", "zanarkand"), ("yojimbo", "calm"), ("anima", "gagazet"), ("magus_sisters", "calm"),
        };

        private static readonly (string Id, string Region)[] Cloisters =
        {
            ("besaid", "besaid"), ("kilika", "kilika"), ("djose", "djose"), ("macalania", "macalania"),
            ("bevelle", "bevelle"), ("zanarkand", "zanarkand"),
        };

        private static readonly (string Id, int Bit, string Region)[] ChocoboCourses =
        {
            ("wobbly", 0x02, "calm"), ("dodger", 0x08, "calm"), ("hyper_dodger", 0x10, "calm"),
            ("catcher", 0x20, "calm"),
        };

        private static readonly (string Id, int Bit, string Region)[] AirshipBits =
        {
            ("baaj", 0, "baaj"), ("besaid_falls", 2, "besaid"), ("password_1", 4, "besaid"),
            ("password_2", 5, "mushroom"), ("password_3", 6, "besaid"), ("omega_ruins", 7, "omega"),
            ("search_4", 8, "miihen"), ("search_5", 9, "mushroom"), ("search_6", 10, "bikanel"),
        };

        public sealed partial class Mod
        {
            /// <summary>The completion record's read window, kept a call to the next (no per-call array).</summary>
            internal byte[] ProgressBuffer;
            /// <summary>The NavMap selection's read window, kept a call to the next.</summary>
            internal byte[] NavBuffer;
            /// <summary>The save fingerprint <see cref="ProgressValue"/> was built from (-1 none yet).</summary>
            internal long ProgressFingerprint = -1;
            /// <summary><c>ffxu.progress.read()</c>'s last answer, kept until the save changes.</summary>
            internal DynValue ProgressValue;
            /// <summary>The NavMap state <see cref="NavValue"/> was built from (0 = inactive, -1 = nothing yet).</summary>
            internal long NavStamp = -1;
            /// <summary><c>ffxu.progress.navmap()</c>'s last answer, kept until the cursor moves (or the map shuts).</summary>
            internal DynValue NavValue;
        }

        /// <summary>
        /// Lane B400 (API 49): the save's completion state as read-only tables — one group per checklist set, each
        /// member with its <c>done</c>, its region key and its missable mark where one exists. Host work: the reads
        /// and the rebuild after a save change are not charged; a call charges only the ask itself. A save that has
        /// not changed gives back the very same table, so a window that polls every frame allocates nothing.
        /// </summary>
        private void Api49(Mod m, Table ffxu)
        {
            var progress = new Table(m.Script);
            progress.Set("read", DynValue.NewCallback((c, a) => ProgressReadCall(m), "read"));
            progress.Set("navmap", DynValue.NewCallback((c, a) => ProgressNavMapCall(m), "navmap"));
            ffxu.Set("progress", ReadOnly(m, progress, ProgressFn));
        }

        /// <summary>A stopped mod's caches go with it.</summary>
        private void StopApi49(Mod m)
        {
            m.ProgressBuffer = null;
            m.NavBuffer = null;
            m.ProgressFingerprint = -1;
            m.ProgressValue = null;
            m.NavStamp = -1;
            m.NavValue = null;
        }

        /// <summary>The read: the whole checklist state, cached until the save changes.</summary>
        private DynValue ProgressReadCall(Mod m)
        {
            m.Budget.Charge(4);
            if (_services is not IModProgress progress)
                return NilWhy(ProgressFn + ".read", "this FFXU has no game behind it");
            m.ProgressBuffer ??= new byte[CompletionRecordBytes];
            if (!progress.ReadCompletion(m.ProgressBuffer))
            {
                m.ProgressFingerprint = -1; // no save: the next read after one loads must rebuild
                m.ProgressValue = null;
                return NilWhy(ProgressFn + ".read", "no save is loaded");
            }
            long fingerprint = (long)BitConverter.ToUInt64(m.ProgressBuffer, OffFingerprint);
            if (fingerprint == m.ProgressFingerprint && m.ProgressValue != null) return m.ProgressValue;
            var value = BuildProgressTable(m, m.ProgressBuffer);
            m.ProgressFingerprint = fingerprint;
            m.ProgressValue = value;
            return value;
        }

        /// <summary>The NavMap read: the cursor's row and the destination it sits on, cached until they move.</summary>
        private DynValue ProgressNavMapCall(Mod m)
        {
            m.Budget.Charge(2);
            if (_services is not IModProgress progress)
                return NilWhy(ProgressFn + ".navmap", "this FFXU has no game behind it");
            m.NavBuffer ??= new byte[CompletionNavMapBytes];
            Array.Clear(m.NavBuffer, 0, m.NavBuffer.Length);
            if (!progress.ReadNavMap(m.NavBuffer))
            {
                if (m.NavStamp == 0 && m.NavValue != null) return m.NavValue; // shut stays cached as shut
                m.NavStamp = 0;
                m.NavValue = NilWhy(ProgressFn + ".navmap", "the NavMap is not open");
                return m.NavValue;
            }
            int row = BitConverter.ToInt32(m.NavBuffer, 4);
            int last = BitConverter.ToInt32(m.NavBuffer, 8);
            int dest = BitConverter.ToInt32(m.NavBuffer, 12);
            int map = BitConverter.ToInt32(m.NavBuffer, 16);
            // A fresh stamp per state; bit 63 marks "active" so it can never collide with the shut stamp 0.
            long stamp = (1L << 63) | ((long)map << 48) | ((long)dest << 32) | ((long)last << 16) | (uint)row;
            if (stamp == m.NavStamp && m.NavValue != null) return m.NavValue;
            var nav = new Table(m.Script);
            nav.Set("active", DynValue.True);
            nav.Set("row", DynValue.NewNumber(row));
            nav.Set("last_row", DynValue.NewNumber(last));
            nav.Set("destination", DynValue.NewNumber(dest));
            nav.Set("map", DynValue.NewNumber(map));
            nav.Set("region", DynValue.NewString(dest > 0 && dest < DestRegion.Length ? DestRegion[dest] : ""));
            var value = ReadOnly(m, nav, ProgressFn + ".navmap");
            m.NavStamp = stamp;
            m.NavValue = value;
            return value;
        }

        /// <summary>Builds the checklist tables from a fresh record (only when the save's fingerprint moved).</summary>
        private DynValue BuildProgressTable(Mod m, byte[] b)
        {
            var script = m.Script;
            uint primers = BitConverter.ToUInt32(b, OffPrimersMask);
            uint acquired = b[OffCelestialAcquired];
            uint half = b[OffCelestialHalf];
            uint full = b[OffCelestialFull];
            uint optional = b[OffOptionalAeons];
            uint cloister = b[OffCloisterChests];
            uint clears = b[OffChocoboClears];
            ushort airship = BitConverter.ToUInt16(b, OffAirshipFound);
            ushort jechtFlags = BitConverter.ToUInt16(b, OffJechtFlags);
            uint jechtTaken = b[OffJechtTaken];
            uint cactuar = b[OffCactuar];
            int best = BitConverter.ToUInt16(b, OffLightning + 4);

            var groups = new Table(script);
            int g = 0;

            // primers (26)
            Table members = Members(m, n =>
            {
                bool ok = (primers & (1u << n)) != 0;
                var row = NewMember(script, $"primer_{n + 1}", ok, PrimerRegions[n]);
                row.Set("missable", DynValue.NewBoolean(PrimerMissable[n]));
                return (row, ok);
            }, 26, out int done);
            SetGroup(m, groups, ++g, Group(m, "primers", done, 26, members));

            // celestials (7): done = the weapon is held; half/full say how far it is powered
            members = Members(m, n =>
            {
                bool ok = (acquired & (1u << n)) != 0;
                var row = NewMember(script, Celestials[n].Id, ok, Celestials[n].Region);
                row.Set("half", DynValue.NewBoolean((half & (1u << n)) != 0));
                row.Set("full", DynValue.NewBoolean((full & (1u << n)) != 0));
                return (row, ok);
            }, Celestials.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "celestials", done, Celestials.Length, members));

            // jecht (10): the nine placed (bits 0..8) then the story tenth
            members = Members(m, n =>
            {
                bool ok = (JechtMembers[n].Story ? jechtTaken : (uint)jechtFlags & (1u << n)) != 0;
                return (NewMember(script, $"sphere_{n + 1}", ok, JechtMembers[n].Region), ok);
            }, JechtMembers.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "jecht", done, JechtMembers.Length, members));

            // aeons (8): the five story summons are not read from the save (groups.md, Unknowns) — they come with
            // known=false and done=false so a window shows them as story steps, not gaps; the three optional are real.
            members = Members(m, n =>
            {
                bool story = n < 5;
                bool ok = !story && (optional & (1u << (n - 5))) != 0;
                var row = NewMember(script, Aeons[n].Id, ok, Aeons[n].Region);
                row.Set("known", DynValue.NewBoolean(!story));
                return (row, ok);
            }, Aeons.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "aeons", done, Aeons.Length, members));

            // dark_aeons (9): bit 7 of each byte is beaten; Penance is its own byte
            members = Members(m, n =>
            {
                bool ok = (b[OffDarkAeons + n] & 0x80) != 0;
                return (NewMember(script, "dark_" + DarkAeons[n].Id, ok, DarkAeons[n].Region), ok);
            }, DarkAeons.Length, out done);
            bool penance = b[OffPenance] == 1;
            members.Set(DarkAeons.Length + 1, ReadOnly(m, NewMember(script, "penance", penance, ""), ProgressFn + ".member"));
            SetGroup(m, groups, ++g, Group(m, "dark_aeons", done + (penance ? 1 : 0), DarkAeons.Length + 1, members));

            // cloister (6): each temple's Destruction Sphere treasure
            members = Members(m, n =>
            {
                bool ok = (cloister & (1u << n)) != 0;
                var row = NewMember(script, Cloisters[n].Id, ok, Cloisters[n].Region);
                row.Set("missable", DynValue.NewBoolean(Cloisters[n].Id == "bevelle"));
                return (row, ok);
            }, Cloisters.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "cloister", done, Cloisters.Length, members));

            // lightning (1): the Venus Sigil chain, done at a 200 streak
            var bolt = new Table(script);
            bolt.Set(1, ReadOnly(m, NewMember(script, "dodge_200", best >= 200, "thunder"), ProgressFn + ".member"));
            Table group = Group(m, "lightning", best >= 200 ? 1 : 0, 1, bolt);
            group.Set("dodged", DynValue.NewNumber(BitConverter.ToUInt16(b, OffLightning + 2)));
            group.Set("best", DynValue.NewNumber(best));
            SetGroup(m, groups, ++g, group);

            // chocobo (4): the trainer's four courses, with the record times
            members = Members(m, n =>
            {
                bool ok = (clears & ChocoboCourses[n].Bit) != 0;
                var row = NewMember(script, ChocoboCourses[n].Id, ok, ChocoboCourses[n].Region);
                row.Set("min", DynValue.NewNumber(b[OffChocoboRecords + n * 3]));
                row.Set("sec", DynValue.NewNumber(b[OffChocoboRecords + n * 3 + 1]));
                row.Set("tenths", DynValue.NewNumber(b[OffChocoboRecords + n * 3 + 2]));
                return (row, ok);
            }, ChocoboCourses.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "chocobo", done, ChocoboCourses.Length, members));

            // cactuar (1): the village opened with its reward sequence done
            bool cactuarDone = cactuar >= 18;
            var village = new Table(script);
            village.Set(1, ReadOnly(m, NewMember(script, "village", cactuarDone, "bikanel"), ProgressFn + ".member"));
            SetGroup(m, groups, ++g, Group(m, "cactuar", cactuarDone ? 1 : 0, 1, village));

            // arena (2): a summary of the 139 capture slots (per-fiend members are the arena window's ground)
            int seen = 0, maxed = 0;
            for (int n = 0; n < CapturesSlots; n++)
            {
                int count = b[OffCaptures + n];
                if (count > 0) seen++;
                if (count >= 10) maxed++;
            }
            var arenaMembers = new Table(script);
            arenaMembers.Set(1, ReadOnly(m, NewMember(script, "first_capture", seen > 0, "calm"), ProgressFn + ".member"));
            arenaMembers.Set(2, ReadOnly(m, NewMember(script, "all_maxed", maxed >= CapturesSlots, "calm"), ProgressFn + ".member"));
            group = Group(m, "arena", (seen > 0 ? 1 : 0) + (maxed >= CapturesSlots ? 1 : 0), 2, arenaMembers);
            group.Set("seen", DynValue.NewNumber(seen));
            group.Set("maxed", DynValue.NewNumber(maxed));
            SetGroup(m, groups, ++g, group);

            // airship (9): the nine discoverable destinations, by found bit
            members = Members(m, n =>
            {
                bool ok = (airship & (1u << AirshipBits[n].Bit)) != 0;
                var row = NewMember(script, AirshipBits[n].Id, ok, AirshipBits[n].Region);
                row.Set("bit", DynValue.NewNumber(AirshipBits[n].Bit));
                return (row, ok);
            }, AirshipBits.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "airship", done, AirshipBits.Length, members));

            var root = new Table(script);
            root.Set("valid", DynValue.True);
            root.Set("mirror", DynValue.NewBoolean(b[OffCelestialMirror] == 1));
            root.Set("primers_count", DynValue.NewNumber(b[OffPrimersCount]));
            root.Set("story", DynValue.NewNumber(BitConverter.ToUInt16(b, OffStory)));
            root.Set("league_wins", DynValue.NewNumber(BitConverter.ToUInt16(b, OffBlitzLeagueWins)));
            root.Set("groups", ReadOnly(m, groups, ProgressFn + ".groups"));
            return ReadOnly(m, root, ProgressFn + ".read");
        }

        /// <summary>Fills a members table from <paramref name="one"/> (id, done, region, extras per member).</summary>
        private Table Members(Mod m, Func<int, (Table Row, bool Done)> one, int count, out int done)
        {
            var members = new Table(m.Script);
            done = 0;
            for (int n = 0; n < count; n++)
            {
                var (row, ok) = one(n);
                if (ok) done++;
                members.Set(n + 1, ReadOnly(m, row, ProgressFn + ".member"));
            }
            return members;
        }

        /// <summary>A member row: <c>{ id, done, missable, region }</c> plus extras.</summary>
        private static Table NewMember(Script script, string id, bool done, string region)
        {
            var row = new Table(script);
            row.Set("id", DynValue.NewString(id));
            row.Set("done", DynValue.NewBoolean(done));
            row.Set("missable", DynValue.False);
            row.Set("region", DynValue.NewString(region));
            return row;
        }

        /// <summary>Puts one group table into the groups list, wrapped read-only (Table.Set takes a DynValue).</summary>
        private void SetGroup(Mod m, Table groups, int index, Table group) =>
            groups.Set(index, ReadOnly(m, group, ProgressFn + ".group"));

        /// <summary>One checklist group: <c>{ id, done, total, members = { ... } }</c>. The members container and the
        /// group itself are handed out read-only here — every level of the view must refuse a write, or a raw table
        /// deeper down would let a mod change the save's mirror (the Api 44 tests pin a group-field write).</summary>
        private Table Group(Mod m, string id, int done, int total, Table members)
        {
            var group = new Table(m.Script);
            group.Set("id", DynValue.NewString(id));
            group.Set("done", DynValue.NewNumber(done));
            group.Set("total", DynValue.NewNumber(total));
            group.Set("members", ReadOnly(m, members, ProgressFn + ".members"));
            return group;
        }
    }
}
