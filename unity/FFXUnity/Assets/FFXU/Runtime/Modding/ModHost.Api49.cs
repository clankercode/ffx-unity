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
        public const int CompletionRecordBytes = 232;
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
        private const int OffAeonFlags = 222;
        /// <summary>Capture slots at <see cref="OffCaptures"/>: the arena list's 139 entries.</summary>
        private const int CapturesSlots = 139;
        /// <summary>The first <see cref="CapturableSlots"/> entries are the area-capturable fiends (counts 0..10); the
        /// rest are the Arena Creations, whose slot is 1 once beaten (arena_captures.rs: 104 + 35 = 139).</summary>
        private const int CapturableSlots = 104;
        /// <summary>The story value from which the tenth Jecht Sphere is held (jecht_spheres.rs TENTH_STORY).</summary>
        private const int JechtTenthStory = 1450;

        /// <summary>Lane B400: the NavMap destination ids (hi/hiku2100's list) and their region keys. Index = id; 0
        /// and 12 are no destination (the event's script never lists 12; its list order is 26, 16, 1, 2, 19, 20,
        /// 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15). Id 6 is Djose Highroad (room
        /// 131) and 21 Mushroom Rock (the password destination): the lane had 6 under Mushroom Rock, so the card
        /// titled the Djose row "Battle Site" and never listed the Djose primer. Same keys as the native
        /// <c>region_of_dest</c>; both tables are pinned to one list by their tests. Lane B554: id 16 (Sin) is
        /// its own region "sin", no longer sharing "bevelle" with id 18 (Highbridge): the two rows listed
        /// Bevelle's members under both, and no member's pieces lie in Sin, so the Sin card now says nothing is
        /// left there while Bevelle's members stay under Highbridge — the row a player picks for Bevelle.</summary>
        private static readonly string[] DestRegion =
        {
            "", "baaj", "besaid", "kilika", "luca", "miihen", "djose", "moonflow", "guadosalam", "thunder",
            "macalania", "bikanel", "", "calm", "gagazet", "zanarkand", "sin", "omega", "bevelle",
            "besaid", "besaid", "mushroom", "besaid", "miihen", "mushroom", "bikanel", "besaid",
        };

        /// <summary>
        /// Lane B400: each Al Bhed Primer's region: the NavMap row a player with the airship takes for it. The places
        /// are Primer Helper's guide's (StreamingAssets/mods/primer-helper/guide.lua, lane B399: which room sets which
        /// primer was read from the game's event scripts), on this API's region keys: the Highroad and the S.S. Winno
        /// wreck are Mi'ihen, Sanubia and Home are Bikanel, Remiem and the Cavern of the Stolen Fayth are the Calm
        /// Lands, the Liki ferry boards at Kilika. Primer I takes the desert's second copy: the salvage ship cannot be
        /// revisited. The lane's table was written from memory (Primer II under Kilika, XI under Mushroom Rock, the
        /// Home primers under Thunder Plains), so the NavMap card listed most missing primers under the wrong row.
        /// </summary>
        private static readonly string[] PrimerRegions =
        {
            "bikanel", "besaid", "kilika", "kilika", "miihen", "luca", "luca", "miihen", "miihen",
            "mushroom", "djose", "moonflow", "guadosalam", "thunder", "macalania", "macalania",
            "bikanel", "bikanel", "bikanel", "bikanel", "bikanel", "bevelle", "calm", "calm", "calm", "omega",
        };

        /// <summary>
        /// Lane B400: the primers whose spot cannot be reached again (the guide's <c>missable</c>): XIX, XX and XXI in
        /// Al Bhed Home and XXII in Bevelle Temple. A test holds both tables to the guide's.
        /// </summary>
        /// <summary>
        /// Lane B400: the primers the game also puts in the Bikanel desert while they are still missing (the guide's
        /// second pickups: the ships' rooms cannot be revisited). The desert's row lists them too, in <c>also</c>.
        /// </summary>
        private static readonly int[] PrimersCopiedToTheDesert = { 1, 3, 5, 14 };
        private static readonly string[] TheDesert = { "bikanel" };

        private static readonly bool[] PrimerMissable =
        {
            false, false, false, false, false, false, false, false, false,
            false, false, false, false, false, false, false, false, false,
            true, true, true, true, false, false, false, false,
        };

        /// <summary>
        /// Lane B400: where each celestial weapon's pieces lie, as NavMap rows: the weapon's row first (it is the
        /// member's <c>region</c>), then in <c>also</c> the rows its crest and sigil lie in when they differ. The
        /// lane's table gave each weapon one row, its crest's, and Yuna's the wrong one, so the NavMap card never
        /// listed a weapon or a sigil kept in another region. The rows follow ff33's playthrough notes (its players
        /// found each piece), not memory.
        /// </summary>
        private static readonly (string Id, string[] Spots)[] Celestials =
        {
            // the weapon and the sigil: the gorge and the chocobo race; the crest: Zanarkand Dome
            ("tidus", new[] { "calm", "zanarkand" }),
            // the weapon: by the arena; the crest: Besaid's shore; the sigil: the summoner's last duel at Remiem
            ("yuna", new[] { "calm", "besaid" }),
            // the weapon: the ravine an airship password opens; the crest and the sigil: the desert
            ("rikku", new[] { "mushroom", "bikanel" }),
            // the weapon: the storm plains' tower the stone spirits lead to; the crest: the mountain; the sigil:
            // the woods' butterfly hunt
            ("kimahri", new[] { "thunder", "gagazet", "macalania" }),
            // the weapon: the gorge's floor (the sword is shown at a statue on the old road); the crest: the old
            // road's south; the sigil: the arena's tenth creation
            ("auron", new[] { "calm", "miihen" }),
            // the weapon: the fayths' hall at Baaj; the crest: the Farplane; the sigil: the storm's bolts
            ("lulu", new[] { "baaj", "guadosalam", "thunder" }),
            // the weapon, the crest and the sigil: the stadium and its league
            ("wakka", new[] { "luca" }),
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

        // Where each is fought, from ff33's playthrough notes and the guides they cite: the village gate, the
        // desert, the north of the storm plains, the temple's approach, the dome, the cavern's end, the mountain
        // gate's trial again, the old road's entrance. The cavern has no row of its own: the player flies to the
        // Calm Lands for it. (The lane's table fought Shiva on Mt. Gagazet.)
        private static readonly (string Id, string Region)[] DarkAeons =
        {
            ("valefor", "besaid"), ("ifrit", "bikanel"), ("ixion", "thunder"), ("shiva", "macalania"),
            ("bahamut", "zanarkand"), ("yojimbo", "calm"), ("anima", "gagazet"), ("magus_sisters", "mushroom"),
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

        // The nine found bits of `SaveData + 0xc81` that API 17's catalog also lists (ModAirshipDestinations.All: the
        // same ids and bits, so a mod joins them on `bit` for the game's own names): bit 2 is Omega Ruins and bit 7
        // Besaid Falls, bit 4 the second and bit 5 the first password destination (hiku2100's search and password
        // branches; ff33's sidequest-state research agrees). The lane had 2/7 and 4/5 crossed.
        private static readonly (string Id, int Bit, string Region)[] AirshipBits =
        {
            ("search_1", 0, "baaj"), ("search_2", 2, "omega"), ("search_3", 7, "besaid"),
            ("search_4", 8, "miihen"), ("search_5", 9, "mushroom"), ("search_6", 10, "bikanel"),
            ("password_1", 5, "mushroom"), ("password_2", 4, "besaid"), ("password_3", 6, "besaid"),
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
            // Lane B572: under FFXU's airship screen (Glass or Minimal) the destination the player is looking at is our
            // cursor's, not the game's hidden list row the board holds still; "The game's" list publishes nothing, so
            // there the game's own cursor stands. Same fields, same meaning: no API change.
            FFXU.Runtime.AirshipMap.AirshipMapSelection.Overlay(m.NavBuffer);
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
            int story = BitConverter.ToUInt16(b, OffStory);
            uint cactuar = b[OffCactuar];
            int best = BitConverter.ToUInt16(b, OffLightning + 4);

            var groups = new Table(script);
            int g = 0;
            Table group;

            // primers (26)
            Table members = Members(m, n =>
            {
                bool ok = (primers & (1u << n)) != 0;
                var row = NewMember(script, $"primer_{n + 1}", ok, PrimerRegions[n]);
                row.Set("missable", DynValue.NewBoolean(PrimerMissable[n]));
                if (Array.IndexOf(PrimersCopiedToTheDesert, n + 1) >= 0) row.Set("also", Regions(m, TheDesert, 0));
                return (row, ok);
            }, 26, out int done);
            SetGroup(m, groups, ++g, Group(m, "primers", done, 26, members));

            // celestials (7): done = the weapon is held. Held is read as held | half | full: the game's own held bit
            // can stay clear after the half step (five developer saves keep a half-powered Spirit Lance without it),
            // so that bit alone under-counted. half/full say how far it is powered.
            members = Members(m, n =>
            {
                bool ok = ((acquired | half | full) & (1u << n)) != 0;
                var (id, spots) = Celestials[n];
                var row = NewMember(script, id, ok, spots[0]);
                if (spots.Length > 1) row.Set("also", Regions(m, spots, 1));
                row.Set("half", DynValue.NewBoolean((half & (1u << n)) != 0));
                row.Set("full", DynValue.NewBoolean((full & (1u << n)) != 0));
                return (row, ok);
            }, Celestials.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "celestials", done, Celestials.Length, members));

            // jecht (10): the nine placed (bits 0..8) then the story tenth, held once the Spring scene is over. The
            // tenth follows the story value itself (jecht_spheres.rs TENTH_STORY), never the record's taken count:
            // that count sums the placed bits, so reading it here marked the tenth done with any placed sphere.
            members = Members(m, n =>
            {
                bool ok = JechtMembers[n].Story ? story >= JechtTenthStory : (jechtFlags & (1u << n)) != 0;
                return (NewMember(script, $"sphere_{n + 1}", ok, JechtMembers[n].Region), ok);
            }, JechtMembers.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "jecht", done, JechtMembers.Length, members));

            // aeons (8): the party save's own flags (g_PlySave slots 8..=17, +0x2c: bit 0 can be summoned, bit 4 ever
            // was: the two bits MsDebugFullSummon sets, the bytes ffxu.save.party().aeons reads). The lane read only the
            // three optional aeons from +0xc7b and sent the five story summons as never done, so the group could not
            // pass 3/8 and no checklist reached its total. The Sisters count once for their three slots; the three
            // optional also answer to +0xc7b (ff33's rule), so either source keeps an aeon obtained.
            members = Members(m, n =>
            {
                bool ok = (n >= 5 && (optional & (1u << (n - 5))) != 0)
                    || (n == 7 ? AeonHeld(b, 7) || AeonHeld(b, 8) || AeonHeld(b, 9) : AeonHeld(b, n));
                return (NewMember(script, Aeons[n].Id, ok, Aeons[n].Region), ok);
            }, Aeons.Length, out done);
            SetGroup(m, groups, ++g, Group(m, "aeons", done, Aeons.Length, members));

            // dark_aeons (8): bit 7 of each byte is beaten. Penance is not a member: the save holds only its unlock
            // (`+0xc91` turns 1 when the last Dark Aeon's exit scene runs, and bit 11 of the destination word is the
            // NavMap's own test; ff33's sidequest-state research), never a win — the lane counted the unlock as a
            // win, so the group read 9/9 before the fight. The group reports `penance_unlocked` instead.
            members = Members(m, n =>
            {
                bool ok = (b[OffDarkAeons + n] & 0x80) != 0;
                return (NewMember(script, "dark_" + DarkAeons[n].Id, ok, DarkAeons[n].Region), ok);
            }, DarkAeons.Length, out done);
            group = Group(m, "dark_aeons", done, DarkAeons.Length, members);
            group.Set("penance_unlocked", DynValue.NewBoolean(b[OffPenance] == 1 || (airship & 0x0800) != 0));
            SetGroup(m, groups, ++g, group);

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
            group = Group(m, "lightning", best >= 200 ? 1 : 0, 1, bolt);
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

            // arena (3): a summary of the 139 capture slots. Slots 0..103 are the area-capturable fiends (0..10
            // each); 104..138 are the Arena Creations, 1 once beaten (arena_captures.rs). The lane asked for ten in
            // all 139, which no save can reach (a creation's slot never passes 1).
            int seen = 0, maxed = 0, beaten = 0;
            for (int n = 0; n < CapturesSlots; n++)
            {
                int count = b[OffCaptures + n];
                if (n < CapturableSlots)
                {
                    if (count > 0) seen++;
                    if (count >= 10) maxed++;
                }
                else if (count > 0) beaten++;
            }
            bool allMaxed = maxed >= CapturableSlots;
            bool allBeaten = beaten >= CapturesSlots - CapturableSlots;
            var arenaMembers = new Table(script);
            arenaMembers.Set(1, ReadOnly(m, NewMember(script, "first_capture", seen > 0, "calm"), ProgressFn + ".member"));
            arenaMembers.Set(2, ReadOnly(m, NewMember(script, "all_maxed", allMaxed, "calm"), ProgressFn + ".member"));
            arenaMembers.Set(3, ReadOnly(m, NewMember(script, "all_creations", allBeaten, "calm"), ProgressFn + ".member"));
            group = Group(m, "arena", (seen > 0 ? 1 : 0) + (allMaxed ? 1 : 0) + (allBeaten ? 1 : 0), 3, arenaMembers);
            group.Set("seen", DynValue.NewNumber(seen));
            group.Set("maxed", DynValue.NewNumber(maxed));
            group.Set("creations", DynValue.NewNumber(beaten));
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
            root.Set("story", DynValue.NewNumber(story));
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

        /// <summary>An aeon's party-save slot says it is obtained: bit 0 (can be summoned) or bit 4 (ever was).</summary>
        private static bool AeonHeld(byte[] record, int slot) => (record[OffAeonFlags + slot] & 0x11) != 0;

        /// <summary>A member's <c>also</c>: the region keys whose NavMap rows list the member besides its own (a
        /// primer's second copy, a celestial weapon's crest or sigil in another region), read-only like the rest.</summary>
        private DynValue Regions(Mod m, string[] regions, int from)
        {
            var list = new Table(m.Script);
            for (int i = from; i < regions.Length; i++) list.Set(i - from + 1, DynValue.NewString(regions[i]));
            return ReadOnly(m, list, ProgressFn + ".member.also");
        }

        /// <summary>A member row: <c>{ id, done, missable, region }</c> plus extras (<c>also</c> on some).</summary>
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
