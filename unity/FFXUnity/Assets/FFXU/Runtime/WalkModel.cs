// FFXU (lane B483, walk-model-mod): who the player walks as in the field. The game's leader, its scripts and saves
// never change: the chosen party member's model is drawn on the leader's actor, posed from the game's Tidus skeleton
// through the canonical rig (the B302/B439 outfit path). Research and reasons: docs/modding.md (API 38) and the lane
// report.
#nullable enable
using System;
using System.Collections.Generic;
using Actor = FFXU.Api.Actor;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B483: the walking-model choice (a party member and an outfit), the model it shows for the leader, and the
    /// rule that says when it may be shown. Pure apart from the choice itself, so the EditMode tests drive it directly.
    /// </summary>
    public static class WalkModel
    {
        /// <summary>The member id that means "the story's own leader" (no swap).</summary>
        public const string Story = "tidus";

        /// <summary>
        /// A character the leader can be drawn as: its standard field model and its HD (c10x) one, the same one where the
        /// game has no other. <see cref="Key"/> (lane B618) is the number the multiplayer mods know it by: 1 to 8 for the
        /// party's, else the game's own model id. <see cref="Motions"/> is where its field moves are: its own resident
        /// groups, or the shared skeleton's (<c>k505</c>) the game keeps a story character's in. Those are read in the order of
        /// the model's own bones (<see cref="ReserveIdle.TryClip(string, string, int, out ReserveIdle.Clip?)"/>).
        /// </summary>
        public readonly struct Member
        {
            public readonly int Key;
            public readonly string Id, Label, Standard, HighDetail, Motions;
            public Member(int key, string id, string label, string standard, string highDetail, string? motions = null)
            { Key = key; Id = id; Label = label; Standard = standard; HighDetail = highDetail; Motions = motions ?? standard; }
        }

        /// <summary>An outfit of a member: its models, whether it needs <c>FFX2_Data.vbf</c>, and whether Remastered shows HD.</summary>
        public readonly struct Outfit
        {
            public readonly string Member, Id, Label, Standard, HighDetail;
            public readonly bool NeedsX2, HighDetailInRemastered;
            public Outfit(string member, string id, string label, string standard, string highDetail, bool needsX2, bool hdInRemastered)
            {
                Member = member; Id = id; Label = label; Standard = standard; HighDetail = highDetail;
                NeedsX2 = needsX2; HighDetailInRemastered = hdInRemastered;
            }
        }

        /// <summary>
        /// The members in the order the owner listed them (Tidus first: the story's own leader), then (lane B618) people of
        /// the story, those the other multiplayer versions have, in their order. Mods know the first so many by their API
        /// (<see cref="PartyMembers"/>, <see cref="Api71Members"/>), so a new one goes to the end.
        /// </summary>
        public static readonly Member[] Members =
        {
            new Member(1, "tidus", "Tidus", "c001", "c101"),
            new Member(2, "yuna", "Yuna", "c002", "c102"),
            new Member(3, "auron", "Auron", "c003", "c103"),
            new Member(5, "wakka", "Wakka", "c005", "c105"),
            new Member(6, "lulu", "Lulu", "c006", "c106"),
            new Member(4, "kimahri", "Kimahri", "c004", "c104"),
            new Member(7, "rikku", "Rikku", "c007", "c107"),
            new Member(8, "seymour", "Seymour", "c008", "c108"),
            new Member(0x20EE, "jecht", "Jecht", "n238", "n238", "k505"),
            new Member(0x20FA, "braska", "Braska", "n250", "n250", "k503"),
            new Member(0x20F8, "yunalesca", "Yunalesca", "n248", "n248", "k502"),
            new Member(0x2101, "cid", "Cid", "n257", "n257", "k504"),
            new Member(0x211B, "kinoc", "Maester Kinoc", "n283", "n283", "k006"),
            new Member(0x20AF, "botta", "Botta", "n175", "n175", "k004"),
        };

        /// <summary>How many of <see cref="Members"/> are the party's; a mod below API 71 knows only these.</summary>
        public const int PartyMembers = 7;
        /// <summary>How many of <see cref="Members"/> a mod at API 71 knows: the party's, Seymour, Jecht and Braska.</summary>
        public const int Api71Members = 10;

        /// <summary>The place in <see cref="Members"/> of the one the multiplayer mods know by <paramref name="key"/>, or -1.</summary>
        public static int IndexOfKey(int key)
        {
            for (int i = 0; i < Members.Length; i++) if (Members[i].Key == key) return i;
            return -1;
        }

        /// <summary>Lane B618: the member the multiplayer mods know by <paramref name="key"/> (<see cref="Member.Key"/>).</summary>
        public static bool TryByKey(int key, out Member member)
        {
            int at = IndexOfKey(key);
            member = at < 0 ? default : Members[at];
            return at >= 0;
        }

        /// <summary>Lane B618: the model whose groups hold the field moves of standard model <paramref name="model"/>.</summary>
        public static string MotionsOf(string model)
        {
            for (int i = 0; i < Members.Length; i++)
                if (string.Equals(Members[i].Standard, model, StringComparison.OrdinalIgnoreCase)) return Members[i].Motions;
            return model;
        }

        /// <summary>
        /// The FFXU outfits a member can walk in: the same models and rules as Settings › Graphics › Character models
        /// (lanes B302, B439), so the wedding dress shows HD in Remastered and the FFX-2 ones need the FFX-2 archive.
        /// </summary>
        public static readonly Outfit[] Outfits =
        {
            new Outfit("yuna", "wedding", "Wedding dress", "c043", "c121", needsX2: false, hdInRemastered: true),
            new Outfit("yuna", "x2-gunner", "FFX-2 Gunner", "x2_c001", "x2_c201", needsX2: true, hdInRemastered: false),
            new Outfit("rikku", "x2-thief", "FFX-2 Thief", "x2_c026", "x2_c202", needsX2: true, hdInRemastered: false),
        };

        private static string _member = Story;
        private static string _outfit = "";
        private static int _revision;

        /// <summary>Lane B618: one mod's override of the choice, for as long as it wants it.</summary>
        public readonly struct Override
        {
            public readonly string Owner, OwnerName, Member, Outfit;
            public Override(string owner, string ownerName, string member, string outfit)
            { Owner = owner; OwnerName = ownerName; Member = member; Outfit = outfit; }
        }

        /// <summary>The overrides, one a mod, in the order they began: the last one is drawn.</summary>
        private static readonly List<Override> Overrides = new List<Override>();

        /// <summary>The chosen member's id (<see cref="Story"/> when none is chosen), also while it is overridden.</summary>
        public static string ChosenMember => _member;
        /// <summary>The chosen outfit's id ("" for the member's own FFX clothes), also while it is overridden.</summary>
        public static string ChosenOutfit => _outfit;
        /// <summary>Whether a mod overrides the choice now, and with what.</summary>
        public static bool Overridden => Overrides.Count > 0;
        public static Override TopOverride => Overrides.Count > 0 ? Overrides[Overrides.Count - 1] : default;
        /// <summary>Who the leader is to be drawn as: the override's member and outfit, else the choice's.</summary>
        public static string ActiveMember => Overrides.Count > 0 ? Overrides[Overrides.Count - 1].Member : _member;
        public static string ActiveOutfit => Overrides.Count > 0 ? Overrides[Overrides.Count - 1].Outfit : _outfit;
        /// <summary>Bumped on every change of the choice and of the overrides.</summary>
        public static int Revision => _revision;
        /// <summary>True when the leader is to be drawn as someone or something other than the story's own Tidus.</summary>
        public static bool Chosen => ActiveMember != Story || ActiveOutfit.Length != 0;
        /// <summary>The mod that made the choice (its stop puts the story's leader back), or null.</summary>
        public static string? Owner { get; private set; }

        // What the renderer did with the choice this frame (ffxu.field.leader_model() and the self-test read it).
        /// <summary>The leader's own game model (<c>c001</c>...), "" when there is no leader in a field room.</summary>
        public static string StoryModel { get; private set; } = "";
        /// <summary>The model drawn on the leader ("" when there is none).</summary>
        public static string ShownModel { get; private set; } = "";
        /// <summary>Why the choice is or is not drawn: off, shown, loading, story (a story leader or a cutscene), battle, minigame, no-rig.</summary>
        public static string Status { get; private set; } = StatusOff;
        /// <summary>Bumped whenever <see cref="StoryModel"/>, <see cref="ShownModel"/>, <see cref="Status"/> or the overrides change.</summary>
        public static int ShownRevision { get; private set; }

        public const string StatusOff = "off", StatusShown = "shown", StatusLoading = "loading", StatusStory = "story",
            StatusBattle = "battle", StatusNoRig = "no-rig", StatusMinigame = "minigame";

        /// <summary>The member with id <paramref name="id"/> (case-insensitive), or -1.</summary>
        public static int MemberIndex(string? id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < Members.Length; i++)
                if (string.Equals(Members[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The outfit <paramref name="id"/> of <paramref name="member"/>, or -1.</summary>
        public static int OutfitIndex(string member, string? id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < Outfits.Length; i++)
                if (string.Equals(Outfits[i].Member, member, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Outfits[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>
        /// Chooses <paramref name="member"/> (null, "" or <see cref="Story"/>: the story's own leader) in
        /// <paramref name="outfit"/> (null, "" or "ffx": the member's FFX clothes). False with <paramref name="error"/> for
        /// an unknown member or outfit. The choice is drawing only; nothing of it is saved by the game. While a mod
        /// overrides it (<see cref="TryOverride"/>) it is kept and not drawn. <paramref name="known"/>: how many of
        /// <see cref="Members"/> there are for who asks.
        /// </summary>
        public static bool TrySet(string? member, string? outfit, string? owner, out string error, int known = int.MaxValue)
        {
            if (!TryRead(member, outfit, known, out string m, out string o, out error)) return false;
            Owner = m == Story && o.Length == 0 ? null : owner;
            if (m == _member && o == _outfit) return true;
            _member = m;
            _outfit = o;
            _revision++;
            return true;
        }

        /// <summary>A member and an outfit as they are kept, or false with why there are no such.</summary>
        private static bool TryRead(string? member, string? outfit, int known, out string m, out string o, out string error)
        {
            m = string.IsNullOrEmpty(member) ? Story : member!.Trim().ToLowerInvariant();
            o = string.IsNullOrEmpty(outfit) || string.Equals(outfit, "ffx", StringComparison.OrdinalIgnoreCase)
                ? "" : outfit!.Trim().ToLowerInvariant();
            int mi = MemberIndex(m);
            if (mi < 0 || mi >= known) { error = $"no member '{m}' ({MemberList(Math.Min(known, Members.Length))})"; return false; }
            if (o.Length != 0 && OutfitIndex(m, o) < 0) { error = $"{m} has no outfit '{o}'{OutfitList(m)}"; return false; }
            error = "";
            m = Members[mi].Id;
            return true;
        }

        private static string MemberList(int known)
        {
            string list = "";
            for (int i = 0; i < known; i++) list += (i == 0 ? "" : ", ") + Members[i].Id;
            return list;
        }

        /// <summary>
        /// Lane B618: draws the leader as <paramref name="member"/> (<see cref="Story"/>: as the game does) for mod
        /// <paramref name="owner"/>, over the choice of <see cref="TrySet"/>, which is kept and drawn again when the last
        /// override ends (<see cref="ClearOverride"/>). A mod has one: another takes its place where it is in the order.
        /// <paramref name="known"/> as for <see cref="TrySet"/>.
        /// </summary>
        public static bool TryOverride(string member, string? outfit, string owner, string ownerName, out string error, int known = int.MaxValue)
        {
            if (!TryRead(member, outfit, known, out string m, out string o, out error)) return false;
            int at = OverrideOf(owner);
            if (at >= 0 && Overrides[at].Member == m && Overrides[at].Outfit == o) return true;
            var made = new Override(owner, ownerName, m, o);
            if (at >= 0) Overrides[at] = made; else Overrides.Add(made);
            _revision++;
            ShownRevision++;
            return true;
        }

        /// <summary>Lane B618: ends <paramref name="owner"/>'s override, if it has one: what is under it is drawn again.</summary>
        public static void ClearOverride(string owner)
        {
            int at = OverrideOf(owner);
            if (at < 0) return;
            Overrides.RemoveAt(at);
            _revision++;
            ShownRevision++;
        }

        private static int OverrideOf(string owner)
        {
            for (int i = 0; i < Overrides.Count; i++) if (Overrides[i].Owner == owner) return i;
            return -1;
        }

        private static string OutfitList(string member)
        {
            string list = "";
            foreach (var o in Outfits) if (o.Member == member) list += (list.Length == 0 ? " (" : ", ") + o.Id;
            return list.Length == 0 ? " (it has none)" : list + ")";
        }

        /// <summary>Ends the choice (the mod that made it stopped): the story's leader is back. Overrides stay.</summary>
        public static void Reset()
        {
            Owner = null;
            if (_member == Story && _outfit.Length == 0) return;
            _member = Story;
            _outfit = "";
            _revision++;
        }

        /// <summary>True when <paramref name="model"/> is the story's Tidus (<c>c001</c> or his HD <c>c101</c>): the only leader swapped.</summary>
        public static bool IsSwappableLeader(string? model) =>
            string.Equals(model, "c001", StringComparison.OrdinalIgnoreCase) || string.Equals(model, "c101", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The model to draw for a leader whose game model is <paramref name="gameModel"/>, or null to draw the game's
        /// own (no choice, or a story leader who is not Tidus: Via Purifico's Yuna, the airship, the blitzball players).
        /// Remastered shows the member's HD model with High-detail field models on (or when the game itself asks for
        /// Tidus's HD <c>c101</c>); an outfit follows the Character models rule; an FFX-2 outfit without the archive,
        /// or one that failed to import (<paramref name="outfitFailed"/>), falls back to the member's own clothes.
        /// </summary>
        public static string? VisualFor(string gameModel, string member, string outfit, bool highDetailField, bool classic,
            bool x2Available, bool outfitFailed = false)
        {
            if (!IsSwappableLeader(gameModel)) return null;
            int mi = MemberIndex(member);
            if (mi < 0) return null;
            // the leader's own character (Tidus on Tidus): its HD field model is the high-detail setting's business
            if (Members[mi].Key == PartyCharacter(gameModel)) return null;
            bool cutsceneModel = string.Equals(gameModel, "c101", StringComparison.OrdinalIgnoreCase);
            bool wantHd = highDetailField && !classic;
            int oi = outfit.Length == 0 || outfitFailed ? -1 : OutfitIndex(Members[mi].Id, outfit);
            string pick;
            if (oi >= 0 && (x2Available || !Outfits[oi].NeedsX2))
            {
                var o = Outfits[oi];
                pick = cutsceneModel || wantHd || (o.HighDetailInRemastered && !classic) ? o.HighDetail : o.Standard;
            }
            else
            {
                var m = Members[mi];
                pick = cutsceneModel || wantHd ? m.HighDetail : m.Standard;
            }
            return string.Equals(pick, gameModel, StringComparison.OrdinalIgnoreCase) ? null : pick;
        }

        /// <summary>The model the current choice, or the override over it, shows for <paramref name="gameModel"/> (see <see cref="VisualFor"/>).</summary>
        public static string? Visual(string gameModel, bool highDetailField, bool classic, bool x2Available, bool outfitFailed = false) =>
            Chosen ? VisualFor(gameModel, ActiveMember, ActiveOutfit, highDetailField, classic, x2Available, outfitFailed) : null;

        /// <summary>True when what is to be drawn is an outfit that needs <c>FFX2_Data.vbf</c>.</summary>
        public static bool ChoiceNeedsX2
        {
            get { int oi = ActiveOutfit.Length == 0 ? -1 : OutfitIndex(ActiveMember, ActiveOutfit); return oi >= 0 && Outfits[oi].NeedsX2; }
        }

        /// <summary>A party model's character (1 Tidus ... 8): <c>c00N</c> or its HD <c>c10N</c>; 0 for any other model.</summary>
        public static int PartyCharacter(string? model)
        {
            if (model == null || model.Length != 4 || (model[0] != 'c' && model[0] != 'C')) return 0;
            if ((model[1] != '0' && model[1] != '1') || model[2] != '0') return 0;
            int n = model[3] - '0';
            return n >= 1 && n <= 8 ? n : 0;
        }

        /// <summary>
        /// True when <paramref name="visual"/> is another party member's model drawn on <paramref name="gameModel"/>'s
        /// actor: their skeletons differ, so it is posed through the canonical rig (never the c00x→c10x bone match,
        /// cloth retarget or drape, which assume one character).
        /// </summary>
        public static bool IsCrossCharacter(string? gameModel, string? visual)
        {
            int a = CharacterOf(gameModel), b = CharacterOf(visual);
            return a != 0 && b != 0 && a != b;
        }

        /// <summary>
        /// Review (B483): the character a model draws: <see cref="PartyCharacter"/> for <c>c00N</c>/<c>c10N</c>, the
        /// member's for an FFXU outfit (the wedding dress and FFX-2 Gunner are Yuna's, the FFX-2 Thief Rikku's),
        /// so an outfit walked on Tidus is another character as the member's own clothes are, and (lane B618) the
        /// <see cref="Member.Key"/> of a story character of <see cref="Members"/>; 0 for any other model.
        /// </summary>
        public static int CharacterOf(string? model)
        {
            int n = PartyCharacter(model);
            if (n != 0 || string.IsNullOrEmpty(model)) return n;
            for (int i = PartyMembers; i < Members.Length; i++)
                if (string.Equals(model, Members[i].Standard, StringComparison.OrdinalIgnoreCase)) return Members[i].Key;
            foreach (var o in Outfits)
            {
                if (!string.Equals(model, o.Standard, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(model, o.HighDetail, StringComparison.OrdinalIgnoreCase)) continue;
                int mi = MemberIndex(o.Member);
                return mi < 0 ? 0 : PartyCharacter(Members[mi].Standard);
            }
            return 0;
        }

        /// <summary>Lane B514: a field move the leader plays, by its place in its character's own move set.</summary>
        public enum Move { None, Stand, Walk, Run, Turn0, Turn1, Turn2, Turn3 }

        /// <summary>
        /// Lane B514: one character's own field moves (motion numbers in its own resident groups): the stand, walk and
        /// run of the <c>.chr</c> move table (header word 0x38: the slots <c>ch_move_motion</c> plays) and the four turns
        /// its field script sets (<c>SetTurnMotions</c> order; 0 where the character sets none).
        /// </summary>
        public readonly struct MoveSet
        {
            public readonly int Character;
            /// <summary>The standard field model, on whose skeleton the moves are (in the groups of <see cref="MotionsOf"/>).</summary>
            public readonly string Model;
            public readonly int Stand, Walk, Run, Turn0, Turn1, Turn2, Turn3;
            public MoveSet(int character, string model, int stand, int walk, int run, int t0, int t1, int t2, int t3)
            {
                Character = character; Model = model; Stand = stand; Walk = walk; Run = run;
                Turn0 = t0; Turn1 = t1; Turn2 = t2; Turn3 = t3;
            }

            /// <summary>The motion number for a move, 0 for a turn it has none for. Who has no run (Yunalesca) walks instead.</summary>
            public int Number(Move m) => m switch
            {
                Move.Stand => Stand, Move.Walk => Walk, Move.Run => Run != 0 ? Run : Walk,
                Move.Turn0 => Turn0, Move.Turn1 => Turn1, Move.Turn2 => Turn2, Move.Turn3 => Turn3,
                _ => 0,
            };

            public Move MoveOf(int number)
            {
                if (number == 0) return Move.None;
                if (number == Stand) return Move.Stand;
                if (number == Walk) return Move.Walk;
                if (number == Run) return Move.Run;
                if (number == Turn0) return Move.Turn0;
                if (number == Turn1) return Move.Turn1;
                if (number == Turn2) return Move.Turn2;
                if (number == Turn3) return Move.Turn3;
                return Move.None;
            }
        }

        /// <summary>
        /// Lane B514: the field move sets, keyed by the motion id's character half (<c>c001</c> is 1, the HD <c>c101</c>
        /// 0x65). Read from each model's <c>.chr</c> move table (research: .scratch of lane B514, numbers only). Lane B618:
        /// a story character's by its <see cref="Member.Key"/>; its motions carry its shared skeleton's id instead.
        /// </summary>
        public static readonly MoveSet[] MoveSets =
        {
            new MoveSet(0x01, "c001", 0x1040, 0x1094, 0x1093, 0x1067, 0x1068, 0x1065, 0x1066), // Tidus
            new MoveSet(0x65, "c101", 0x104e, 0x1050, 0x104f, 0, 0, 0, 0),                     // Tidus, HD
            new MoveSet(0x02, "c002", 0x100a, 0x1045, 0x1044, 0x1021, 0x1022, 0x101f, 0x1020), // Yuna (Via Purifico)
            new MoveSet(0x03, "c003", 0x1064, 0x1065, 0x1066, 0x106a, 0x1069, 0x106c, 0x106b), // Auron
            new MoveSet(0x04, "c004", 0x1028, 0x1024, 0x1023, 0x102a, 0x1029, 0x102c, 0x102b), // Kimahri
            new MoveSet(0x05, "c005", 0x102e, 0x1033, 0x1035, 0x1030, 0x102f, 0x1032, 0x1031), // Wakka
            new MoveSet(0x06, "c006", 0x1029, 0x1022, 0x1023, 0x102b, 0x102a, 0x102d, 0x102c), // Lulu
            new MoveSet(0x07, "c007", 0x1047, 0x1044, 0x1045, 0, 0, 0, 0),                     // Rikku
            new MoveSet(0x08, "c008", 0x103e, 0x1050, 0x103f, 0, 0, 0, 0),                     // Seymour
            new MoveSet(0x20EE, "n238", 0x1004, 0x1005, 0x1006, 0, 0, 0, 0),                   // Jecht (k505)
            new MoveSet(0x20FA, "n250", 0x1002, 0x1003, 0x1004, 0, 0, 0, 0),                   // Braska (k503)
            new MoveSet(0x20F8, "n248", 0x100c, 0x100d, 0, 0, 0, 0, 0),                        // Yunalesca (k502): no run
            new MoveSet(0x2101, "n257", 0x1008, 0x1009, 0x100a, 0, 0, 0, 0),                   // Cid (k504)
            new MoveSet(0x211B, "n283", 0x1002, 0x1001, 0x1000, 0, 0, 0, 0),                   // Maester Kinoc (k006)
            new MoveSet(0x20AF, "n175", 0x1001, 0x1002, 0x101c, 0, 0, 0, 0),                   // Botta (k004)
        };

        /// <summary>How much faster than itself a walk plays that stands in for a run. Yunalesca's covers about 22 units a second and a
        /// runner about 57: at its own speed she glides, and fast enough for the ground her legs whirl.</summary>
        public const float WalkAsRunRate = 1.6f;

        /// <summary>How fast <paramref name="character"/>'s clip for <paramref name="move"/> plays, 1 its own speed: only the walk of
        /// who has no run differs (<see cref="WalkAsRunRate"/>).</summary>
        public static float MoveRate(int character, Move move)
        {
            if (move != Move.Run) return 1f;
            int si = SetIndex(character);
            return si >= 0 && MoveSets[si].Run == 0 ? WalkAsRunRate : 1f;
        }

        private static int SetIndex(int character)
        {
            for (int i = 0; i < MoveSets.Length; i++) if (MoveSets[i].Character == character) return i;
            return -1;
        }

        /// <summary>Lane B514: which field move a whole motion id (<c>character &lt;&lt; 16 | number</c>) is, or None.</summary>
        public static Move MoveOf(uint motion)
        {
            int si = SetIndex((int)(motion >> 16));
            return si < 0 ? Move.None : MoveSets[si].MoveOf((int)(motion & 0xffff));
        }

        /// <summary>
        /// Lane B514: the shown model's own motion for what the leader plays: when <paramref name="visual"/> is another
        /// party character than the motion's (<see cref="CharacterOf"/>: an outfit is its member's) and the leader's
        /// motion is one of its field moves (stand, walk, run, a turn), the shown character's own move of that kind, in
        /// <paramref name="model"/>'s resident groups (the member's standard model: the HD and outfit models carry only
        /// some or none of the set). False for any other motion (a scripted one: the leader's own is retargeted then).
        /// </summary>
        public static bool TryOwnMotion(string? visual, uint leaderMotion, out string model, out int motion)
        {
            model = "";
            motion = 0;
            int leaderSet = SetIndex((int)(leaderMotion >> 16));
            if (leaderSet < 0) return false;
            int shown = CharacterOf(visual);
            int leaderCharacter = PartyCharacter(MoveSets[leaderSet].Model);
            if (shown == 0 || shown == leaderCharacter) return false;
            var move = MoveSets[leaderSet].MoveOf((int)(leaderMotion & 0xffff));
            if (move == Move.None) return false;
            int si = SetIndex(shown);
            if (si < 0) return false;
            int number = MoveSets[si].Number(move);
            if (number == 0) return false;
            model = MoveSets[si].Model;
            motion = number;
            return true;
        }

        /// <summary>
        /// Lane B514: where the shown character's own clip is at the drawn moment, in seconds: the leader's motion frame
        /// (<paramref name="frame1"/>, blended from <paramref name="frame0"/> by <paramref name="alpha"/> when the
        /// previous update played the same motion, across the loop's wrap) as a share of the leader's motion span,
        /// stretched over the own clip, so the shown character steps with the leader's timing.
        /// </summary>
        public static float OwnClipSeconds(float frame0, float frame1, bool samePrevious, float alpha, float start,
            float length, int clipFrames, float clipFps, bool loop)
        {
            if (clipFrames <= 1 || !(clipFps > 0f)) return 0f;
            float game = frame1;
            if (samePrevious && float.IsFinite(frame0))
            {
                if (frame1 < frame0 && length > 0f) frame1 += length;
                float t = alpha < 0f ? 0f : alpha > 1f ? 1f : alpha;
                game = frame0 + (frame1 - frame0) * t;
            }
            return Animation.ClipSampling.ClipFrame(game, start, length, clipFrames, clipFps, loop) / clipFps;
        }

        /// <summary>Lane B514: whether a field move loops (stand, walk, run) or plays once (a turn).</summary>
        public static bool Loops(Move move) => move == Move.Stand || move == Move.Walk || move == Move.Run;

        /// <summary>
        /// Lane B568: where the shown character's own clip for leader move <paramref name="move"/> is at the drawn moment,
        /// in seconds. Steps (walk, run) and turns keep the leader's timing (<see cref="OwnClipSeconds"/>). A stand has no
        /// steps to keep in time, so it plays at its own rate on game time <paramref name="gameTime"/>: one game update
        /// of 1/30 s moves it 1/30 s at any game speed. Stretched over the leader's stand (Tidus's is 40 frames), Auron's
        /// long stand ran several times too fast, his arm swinging through it. Neither does a walk that stands in for a run
        /// (<paramref name="rate"/> not 1, <see cref="MoveRate"/>): its steps are not the leader's.
        /// </summary>
        public static float OwnClipTime(Move move, double gameTime, float frame0, float frame1, bool samePrevious,
            float alpha, float start, float length, int clipFrames, float clipFps, float rate = 1f)
        {
            if (move != Move.Stand && rate == 1f)
                return OwnClipSeconds(frame0, frame1, samePrevious, alpha, start, length, clipFrames, clipFps, Loops(move));
            if (clipFrames <= 1 || !(clipFps > 0f) || !double.IsFinite(gameTime)) return 0f;
            double len = clipFrames / (double)clipFps;
            double t = gameTime * rate % len;
            if (t < 0) t += len;
            return (float)t;
        }

        /// <summary>
        /// Lane B568: the shown character's own model (its standard field model, where its motions are) and the motion its
        /// bones the leader's retargeted motion cannot reach (a tail, an arm, fingers) take while that motion plays: its
        /// battle idle, of the same pose set as the parts it shows then (<see cref="WalkerHiddenParts"/>: Auron's free arm
        /// with its battle hand). One without a battle idle (lane B618: Jecht, Braska) rests in its field stand. False for a
        /// model that is not a member with a move set.
        /// </summary>
        public static bool TryOwnRest(string? visual, out string model, out int motion) =>
            TryOwnRest(visual, PoseSet.Battle, out model, out motion);

        /// <summary>
        /// Lane B570: a character's two pose sets. Auron's standard model carries both arms and shows one by the set it is
        /// posed in (<see cref="HiddenParts.PoseParts"/>): the free arm on battle poses, the arm tucked in his coat on field
        /// poses. His HD model (<c>c103</c>) has only the tucked arm as mesh, so it is a field-only model.
        /// </summary>
        public enum PoseSet { Battle, Field }

        /// <summary>
        /// Lane B570: <see cref="TryOwnRest"/> for pose set <paramref name="set"/>: the battle idle, or for a field-only
        /// model (<see cref="PoseSet.Field"/>) the member's field stand, so the parts that model carries (HD Auron's tucked
        /// arm) rest in a pose of their own set under the leader's motion.
        /// </summary>
        public static bool TryOwnRest(string? visual, PoseSet set, out string model, out int motion)
        {
            model = "";
            motion = 0;
            int si = SetIndex(CharacterOf(visual));
            if (si < 0) return false;
            model = MoveSets[si].Model;
            motion = set == PoseSet.Field ? 0 : ReserveIdle.BattleIdle(model);
            if (motion <= 0) motion = MoveSets[si].Stand;
            return motion > 0;
        }

        /// <summary>
        /// Whether the walker <paramref name="visual"/>'s own bones take its own rest in the Classic look too, where it
        /// otherwise plays the leader's motion only: the people of the story whose motions are a shared skeleton's
        /// (<see cref="Member.Motions"/>), and Seymour (<see cref="ClassicPlaysOwnMoves"/>). In the bind pose Yunalesca's
        /// hair hangs four units into the ground.
        /// </summary>
        public static bool OwnRestInClassic(string? visual)
        {
            if (ClassicPlaysOwnMoves(visual)) return true;
            int at = IndexOfKey(CharacterOf(visual));
            return at >= PartyMembers && Members[at].Motions != Members[at].Standard;
        }

        /// <summary>
        /// Classic plays the leader's retargeted motion for every walker except Seymour. His robe legs
        /// (<c>c008</c>/<c>c108</c> Cloth.0 and Cloth.1) are not canonical, and only his own clips pose them. Those clips
        /// are on his own model, so they play in Classic as they do in Remastered. The leader's motion left the robe at
        /// the bind pose, a stiff skirt at the hips. The garment-leg chains stay off the drape solver.
        /// </summary>
        public static bool ClassicPlaysOwnMoves(string? visual) => CharacterOf(visual) == 8;

        /// <summary>
        /// Lane B570: the pose set the walker is in: <paramref name="fixedSet"/> for a model whose mesh carries the parts of
        /// one set only (<see cref="Looks.ModelDetail.SkeletonRetargetMap.FixedPoseSet"/>), else its own field move's
        /// (<paramref name="ownMove"/>) or the leader's retargeted motion's (battle: the free arm that motion moves).
        /// </summary>
        public static PoseSet WalkerPoseSet(bool ownMove, PoseSet? fixedSet) =>
            fixedSet ?? (ownMove ? PoseSet.Field : PoseSet.Battle);

        /// <summary>
        /// Lane B570 (B568's own-pose choice): what poses the walker <paramref name="visual"/> this frame. Its own field
        /// move for leader motion <paramref name="leaderMotion"/> when <paramref name="ownMoves"/> and the clip is read
        /// (returns that motion, <paramref name="clipModel"/> its model, <paramref name="clip"/> the clip); otherwise 0, the
        /// leader's retargeted motion, with <paramref name="rest"/> the clip its own bones rest in (the set's rest,
        /// <see cref="TryOwnRest(string?, PoseSet, out string, out int)"/>; null while it is read or when it has none).
        /// </summary>
        internal static int WalkerClips(string? visual, uint leaderMotion, bool ownMoves, PoseSet? fixedSet,
            out string clipModel, out ReserveIdle.Clip? clip, out ReserveIdle.Clip? rest, out int restMotion)
        {
            rest = null;
            restMotion = 0;
            if (ownMoves && TryOwnMotion(visual, leaderMotion, out clipModel, out int motion)
                && ReserveIdle.TryClip(clipModel, MotionsOf(clipModel), motion, out clip) && clip != null)
                return motion;
            clipModel = "";
            clip = null;
            if (TryOwnRest(visual, WalkerPoseSet(false, fixedSet), out string restModel, out restMotion)
                && ReserveIdle.TryClip(restModel, MotionsOf(restModel), restMotion, out var r))
                rest = r;
            return 0;
        }

        /// <summary>
        /// Lane B568: the models the walking model <paramref name="visual"/> hides, by the pose set it plays: its own
        /// field move (<paramref name="ownMove"/>) takes its field parts (Auron's arm tucked in his coat), the leader's
        /// retargeted motion its battle parts (his free arm, which that motion moves). The game's hidden models of the
        /// leader are another character's and never apply. Only the member's standard model splits its parts by model
        /// id; its HD and outfit models hide none.
        /// </summary>
        public static ulong WalkerHiddenParts(string? visual, bool ownMove)
        {
            if (string.IsNullOrEmpty(visual)) return 0UL;
            return HiddenParts.ForPose(0UL, visual!, battlePose: !ownMove);
        }

        /// <summary>
        /// Lane B514: how long (game seconds) the walker fades from its last pose into a new source (its own clip, another
        /// own clip, or the leader's retargeted motion): the game's own blend length (<paramref name="hokan"/> updates of
        /// 1/30 s) when it blends, else four updates.
        /// </summary>
        public static float FadeSeconds(int hokan) => (hokan > 1 ? hokan : 4) / 30f;

        /// <summary>Lane B514: the new source's weight <paramref name="elapsed"/> game seconds into a fade of <paramref name="seconds"/>.</summary>
        public static float FadeWeight(double elapsed, float seconds)
        {
            if (!(seconds > 0f) || !(elapsed < seconds)) return 1f;
            return elapsed <= 0 ? 0f : (float)(elapsed / seconds);
        }

        /// <summary>
        /// Review (B483): whether a change of choice keeps drawing <paramref name="previous"/> on a
        /// <paramref name="gameModel"/> leader until the new one is ready: any walker the leader can show, members
        /// and outfits alike (an outfit-to-outfit change drew a frame of the story's Tidus between).
        /// </summary>
        public static bool IsWalkerOf(string gameModel, string previous) =>
            previous.Length > 0 && PoolKey(gameModel, previous) != null;

        /// <summary>
        /// Review (B483): the most frames the leader keeps the walker while the story's model is not posed yet (the
        /// walker is gone, by a cut, the mod going off or a story leader). Past it the story's model is drawn as it
        /// loads, as before.
        /// </summary>
        public const int MaxHandBackFrames = 90;

        /// <summary>
        /// Review (B483): whether the leader keeps drawing the walker this frame although the choice no longer applies.
        /// The slot must still hold the walker (<paramref name="walkerOnSlot"/>) and the story's model must not be ready
        /// (not loaded and posed). Without this the leader is an empty node, invisible, until the story's model loads:
        /// a room entered with the walker never made the story's Tidus, so the first cut of its scene had no leader.
        /// Battle never keeps it (the battle draws its own party), nor does a story model that failed to load, nor a
        /// hand-back past <see cref="MaxHandBackFrames"/>.
        /// </summary>
        public static bool KeepsWalker(bool battle, bool walkerOnSlot, bool storyReady, bool storyFailed, int heldFrames) =>
            !battle && walkerOnSlot && !storyReady && !storyFailed && heldFrames < MaxHandBackFrames;

        /// <summary>The native mini-game reason that is not a game the player plays: the lightning dodge (10).</summary>
        public const uint LightningReason = 10;

        /// <summary>
        /// Whether a mini-game <paramref name="state"/> is a game the player plays (any native reason but the
        /// lightning dodge, whose raw-pad loop runs for the whole Thunder Plains room). Lane B573: this no longer
        /// decides who is drawn (<see cref="Decide"/> reads the leader's model); it only names why a leader the game
        /// swapped (a chocobo in the Calm Lands trainer or the Remiem race) shows the story's model.
        /// </summary>
        public static bool IsMinigame(uint state)
        {
            uint reason = state & 0xff;
            return reason != 0 && reason != LightningReason;
        }

        /// <summary>
        /// Lane B573: this frame's verdict for the chosen model on a leader whose game model is
        /// <paramref name="leaderModel"/>: <see cref="StatusShown"/> when the choice applies (the renderer may still
        /// wait for it to load), else why not. The rule reads the leader's state, never a mini-game's but one: a
        /// game that really takes the leader over swaps its model (the chocobo <c>f051</c>, the blitzball players,
        /// the airship), and only Tidus (<see cref="IsSwappableLeader"/>) is drawn as the choice. Background loops
        /// the player walks Tidus through with control (Sin's icicle and Gagazet's ring challenge loops, the
        /// Macalania Temple patrol, the butterfly and cactuar hunts, the Bevelle conveyor, the lightning dodge) keep
        /// the walker, and a state that toggles cannot make it flicker (owner, 2026-12-20, sins05). Battles and
        /// blitzball (<paramref name="battle"/>) draw the game's own party; story scenes are the gate's
        /// (<paramref name="gateOn"/>). The one reason read is the Jecht Shot's raw-pad loop
        /// (<see cref="RawPadReason"/>), which draws the story's Tidus whatever the player flag says; the gate holds
        /// it for the whole game (<see cref="Gate.RawPad"/>, <paramref name="rawPad"/>), so it cannot flicker either.
        /// <paramref name="minigameState"/> only names why a swapped leader is shown as the game's.
        /// </summary>
        public static string Decide(bool chosen, bool gateOn, bool battle, bool rawPad, uint minigameState, string leaderModel)
        {
            if (!chosen) return StatusOff;
            if (battle) return StatusBattle;
            bool tidus = IsSwappableLeader(leaderModel);
            // review (B573): the Jecht Shot's raw-pad loop plays Tidus's kicks and may never cut or fade; the player
            // flag is not read (no run of swin00/swin02 shows whether the loop keeps it, and no other event has such a
            // loop under control: the census of the 329 event scripts finds the dodge's, which is reason 10)
            if (gateOn && tidus && !rawPad) return StatusShown;
            return rawPad || !tidus && IsMinigame(minigameState) ? StatusMinigame : StatusStory;
        }

        /// <summary>
        /// The native mini-game reason of a raw-pad loop (1: the Jecht Shot in swin00/swin02, whose kicks play the
        /// story's Tidus). Review (B573): it drops the walker as a scene would, as nothing promises the loop a camera
        /// cut or a lasting fade. The gate reads it (<see cref="Gate.Step"/>), so the drop lasts the whole game
        /// (<see cref="Gate.RawPad"/>).
        /// </summary>
        public const uint RawPadReason = 1;

        /// <summary>
        /// Which actor is the field leader. The player flag says so while the player has control; every event that
        /// takes control clears it while the actor stays on its slot (lane B541), so the leader is also the actor on
        /// the slot the player was last flagged on in this room. Lane B573: a room is often entered without control
        /// (a walk-in, Sin's sins09 into sins04; owner, 2026-12-20): no actor is flagged there yet and no slot is
        /// known, so during the room's walk-in (<see cref="Gate.WalkIn"/>) the leader is the visible actor with the
        /// character id (<see cref="Actor.Id"/>) the player led before while it plays one of its field moves (stand,
        /// walk, run, a turn: <see cref="MoveOf(uint)"/>), and its slot only for as long as the walk-in lasts and it
        /// plays them. Review (B573): outside a walk-in (the scene after a battle, a story scene entered long after
        /// control) no flag means no leader, so the story's Tidus is drawn as before; a story scene that fades into
        /// another room like a walked exit plays the scene's own motions there, which no field move matches. What is
        /// remembered lasts no longer than the choice and the save: the renderer calls <see cref="Reset"/> when the
        /// choice goes off and while a save load is queued, so a loaded room starts as the boot load of that save
        /// does (the story's Tidus until the player is flagged there). Allocation-free: <see cref="Begin"/>,
        /// <see cref="Offer"/> for each actor, then <see cref="End"/>.
        /// </summary>
        public sealed class LeaderTrack
        {
            private int _slot = -1, _id = -1;
            private bool _slotFlagged;
            private string _room = "";
            private Actor? _flagged, _onSlot, _byId;

            /// <summary>The character id of the last flagged leader (-1: none yet), for the tests.</summary>
            public int Id => _id;

            public void Begin(string room)
            {
                if (!string.Equals(room, _room, StringComparison.Ordinal)) { _room = room; _slot = -1; _slotFlagged = false; }
                _flagged = _onSlot = _byId = null;
            }

            public void Offer(Actor a)
            {
                if (a.Model.Length == 0) return;
                if (a.Player) { _flagged ??= a; return; }
                if (_slot >= 0 && a.Slot == _slot) _onSlot ??= a;
                if (_id >= 0 && a.Id == _id && a.Hidden == 0 && MoveOf(a.Motion) != Move.None) _byId ??= a;
            }

            /// <summary>
            /// This frame's leader. <paramref name="walkIn"/>: the room's walk-in (<see cref="Gate.WalkIn"/>), the
            /// only time the leader is found without a flag in this room.
            /// </summary>
            public Actor? End(bool walkIn)
            {
                Actor? leader;
                if (_flagged != null)
                {
                    leader = _flagged;
                    _id = leader.Id;
                    _slot = leader.Slot;
                    _slotFlagged = true;
                }
                else if (_onSlot != null && (_slotFlagged || walkIn && MoveOf(_onSlot.Motion) != Move.None)) leader = _onSlot;
                else if (_slot < 0 && walkIn && _byId != null)
                {
                    leader = _byId;
                    _slot = leader.Slot;
                    _slotFlagged = false;
                }
                else leader = null;
                _flagged = _onSlot = _byId = null;
                return leader;
            }

            public void Reset()
            {
                _slot = _id = -1;
                _slotFlagged = false;
                _room = "";
                _flagged = _onSlot = _byId = null;
            }
        }

        /// <summary>
        /// Lane B541: whether this frame directs a story scene, the one loss of control that puts the story's Tidus
        /// back. The owner (2026-12-18: "walking model doesn't stay the same for save spheres (but should)") keeps
        /// the walker through every interaction. A live census (talks, chests, a save sphere, a story scene;
        /// developer saves 6 and 71; rooms bsil00, bsvr00, sins04, bvyt04) found them alike frame by frame: control
        /// lost, the player flag cleared, the leader on its slot, a window, a motion outside the field table. So no
        /// window and no motion tells them apart (B525's rule read every talk as a scene). What only a scene does is
        /// direct the shot: a camera cut or a screen fade while the player has no control. None of the 35 interactions
        /// censused had either; the story scene faded a second in. Battles, map changes and other rooms are kept out
        /// by <see cref="Gate.Step"/> and <see cref="EndsWalker"/>.
        /// </summary>
        public static bool IsScene(bool playerControl, bool cut, bool fading) => !playerControl && (cut || fading);

        /// <summary>
        /// One story-scene step's verdict for <see cref="Gate.Step"/>: the scene ends the walker only while the
        /// player has no control, the room did not change and it is not a map change; anything else (a chest, a
        /// platform, a save sphere, a room change) keeps it.
        /// </summary>
        public static bool EndsWalker(bool playerControl, bool mapChange, bool sameRoom, bool scene) =>
            !playerControl && !mapChange && sameRoom && scene;

        private static readonly Dictionary<string, Dictionary<string, string>> Keys = BuildKeys();

        private static Dictionary<string, Dictionary<string, string>> BuildKeys()
        {
            var keys = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in new[] { "c001", "c101" })
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var m in Members) { Add(row, game, m.Standard); Add(row, game, m.HighDetail); }
                foreach (var o in Outfits) { Add(row, game, o.Standard); Add(row, game, o.HighDetail); }
                keys[game] = row;
            }
            return keys;
        }

        private static void Add(Dictionary<string, string> row, string game, string visual)
        {
            if (!string.Equals(game, visual, StringComparison.OrdinalIgnoreCase)) row[visual] = game + ">" + visual;
        }

        /// <summary>The pool key of a walking-model swap, built once (no string per frame), or null for any other pair.</summary>
        public static string? PoolKey(string gameModel, string visual) =>
            Keys.TryGetValue(gameModel, out var row) && row.TryGetValue(visual, out var key) ? key : null;

        /// <summary>The renderer's report of this frame (see <see cref="Status"/>).</summary>
        public static void Report(string storyModel, string shownModel, string status)
        {
            if (storyModel == StoryModel && shownModel == ShownModel && status == Status) return;
            StoryModel = storyModel;
            ShownModel = shownModel;
            Status = status;
            ShownRevision++;
        }

        /// <summary>Review B534: the windows the walk self-test logs the C# cloth's hang in.</summary>
        internal static readonly string[] HangWindows = { "walk start", "walk steady", "stand" };

        /// <summary>
        /// Review B534: the window (<see cref="HangWindows"/>) of a frame of the walk self-test's phase, by the game
        /// seconds since the phase began: a walk's first half second is its start (the step off, and the turn to the
        /// stick's way: at ×0.5 that is a second of real time), the rest its steady walk.
        /// </summary>
        internal static int HangWindow(string phase, float gameSeconds) => phase == "stand" ? 2 : gameSeconds < 0.5f ? 0 : 1;

        /// <summary>For the tests: no choice, no override and nothing reported.</summary>
        internal static void ResetForTest()
        {
            Overrides.Clear();
            _member = Story;
            _outfit = "";
            Owner = null;
            _revision++;
            StoryModel = ShownModel = "";
            Status = StatusOff;
            ShownRevision++;
        }

        /// <summary>
        /// When the choice may be drawn. On while the player controls the leader, and kept through every loss of
        /// control (a talk, a chest, a save sphere, a lift ride, a battle, a room change): the leader's slot keeps
        /// the walker. Only a story scene (<see cref="EndsWalker"/> over <see cref="IsScene"/>: a camera cut or a
        /// fade while the player has no control) puts the story's Tidus back, once it lasts (<see cref="ConfirmTicks"/>).
        /// In a room the player has controlled the leader in, any such scene counts; in a room just entered, only
        /// one after its entry (<see cref="EntryTicks"/>). Never in battle (the battle draws the game's own party).
        /// Lane B573: mini-games are not read here (<see cref="Decide"/>), but for one: review (B573), the Jecht
        /// Shot's raw-pad loop (<see cref="RawPadReason"/> in the mini-game state <see cref="Step"/> takes) drops
        /// the walker for the whole game (<see cref="RawPad"/>).
        /// </summary>
        public sealed class Gate
        {
            private bool _on, _armed, _cut, _carry, _rawPadSticky;
            private string _level = "";
            private uint _update;
            private int _pending, _exit, _entry, _walkIn, _sinceControl = NoControlLong, _rawPad;

            /// <summary>Ticks without control that count as "long ago" (and after a battle).</summary>
            private const int NoControlLong = 1 << 20;

            /// <summary>
            /// Lane B541: game updates without control that a cut or a fade must be followed by before it counts as a
            /// scene: half a second at the game's 30 updates a second, whatever the frame rate or the game speed. A
            /// fade that gives control back at once is no scene — and neither is a fade that merely ends: a talk
            /// begun on a room's fade-in tail must not hand back 15 updates later (reviewer, x-left sphere run
            /// 20261218-154328). A fade counts only if it is still running when the confirm expires; a cut counts
            /// from its onset.
            /// </summary>
            public const int ConfirmTicks = 15;

            /// <summary>
            /// Lane B541: game updates after a fade's hand-back in which a change of room takes the walker along
            /// instead: a walked exit loses control, fades, and changes the map shortly after.
            /// </summary>
            public const int ExitTicks = 90;

            /// <summary>
            /// Lane B573: a room's entry, in game updates without a fade, before a cut or a fade there can be a scene.
            /// Entering a room cuts the camera to it and fades it in, often while the leader walks in without control
            /// (owner, 2026-12-20, sins04): that is no scene. Its fade-in restarts the count; after it, a third of a
            /// second covers the entry's camera cut. A room that opens on a cutscene hands back at its first cut or
            /// lasting fade after that.
            /// </summary>
            public const int EntryTicks = 10;

            /// <summary>
            /// Review (B573): game updates since the player last had control within which a change of room is a walked
            /// exit (the exit's own fade and load), so the new room's walk-in may carry the leader by character id
            /// (<see cref="LeaderTrack"/>). A story scene that fades into another room has held control longer; a
            /// battle never counts.
            /// </summary>
            public const int WalkInReach = 120;

            /// <summary>
            /// Review (B573): game updates without control and without a fade that a room's walk-in lasts at most:
            /// three seconds of the leader walking in by script (sins04's is about two). Control ends it at once.
            /// </summary>
            public const int WalkInTicks = 90;

            /// <summary>
            /// Review (B573): game updates the Jecht Shot's drop outlasts a raw-pad loop that ran while the player kept
            /// control (no event of the game is known to run one that way): a kick's animation between two polls.
            /// </summary>
            public const int RawPadHold = 60;

            public bool On => _on;

            /// <summary>
            /// Review (B573): the room was entered by a walked exit and the player has not had control here yet: the
            /// leader may be found by its character id (<see cref="LeaderTrack.End"/>).
            /// </summary>
            public bool WalkIn => _on && _walkIn > 0;

            /// <summary>
            /// Review (B573): the Jecht Shot's raw-pad loop drops the walker this update (<see cref="Decide"/>): seen
            /// while the player had no control, until the player has control again (the loop leaves and returns
            /// between kicks and attempts: the leader must not flip with it); seen with control, for
            /// <see cref="RawPadHold"/> updates after it was last seen. A battle or another room ends it.
            /// </summary>
            public bool RawPad => _rawPad > 0;

            /// <summary>
            /// One game update (<paramref name="update"/>, the snapshot's update number): the same update drawn
            /// again counts nothing, and updates skipped between two drawn frames count as that many ticks.
            /// <paramref name="minigameState"/>: this update's native mini-game state, read for its raw-pad loop. It
            /// is required here (review, B573): with a default, a call that passes only the update number bound to
            /// the one-tick overload and read the number as the state.
            /// </summary>
            public bool Step(bool playerControl, bool battle, bool mapChange, string level, bool cut, bool fading,
                uint update, uint minigameState)
            {
                long gap = (long)update - (long)_update;
                if (gap == 0) return _on;
                _update = update;
                return Advance(playerControl, battle, mapChange, level, cut, fading,
                    gap < 0 || gap > 60 ? 1 : (int)gap, minigameState);
            }

            /// <summary>
            /// One tick (for the tests): returns whether the choice applies to the leader now. Lane B541:
            /// <paramref name="cut"/> (a camera cut) and <paramref name="fading"/> (a screen fade) are a scene's
            /// direction while the player has no control (<see cref="IsScene"/>). Windows and motions are not read:
            /// every interaction has them too. Another room (also after a battle's) starts with its entry
            /// (<see cref="EntryTicks"/>), so its fade-in is no scene. <paramref name="minigameState"/>: the
            /// mini-game state of this tick (no update number here: that is the eight-argument <see cref="Step"/>).
            /// </summary>
            public bool Step(bool playerControl, bool battle, bool mapChange, string level, bool cut = false,
                bool fading = false, uint minigameState = 0) =>
                Advance(playerControl, battle, mapChange, level, cut, fading, 1, minigameState);

            private bool Advance(bool playerControl, bool battle, bool mapChange, string level, bool cut, bool fading,
                int ticks, uint minigameState)
            {
                bool sameRoom = level == _level;
                // review (B573): the Jecht Shot's drop lasts the whole game (RawPad): without control, until the
                // player has control again; with control, RawPadHold updates after the loop was last seen
                if (!sameRoom || battle) { _rawPad = 0; _rawPadSticky = false; }
                else if ((minigameState & 0xff) == RawPadReason) { _rawPad = RawPadHold; _rawPadSticky |= !playerControl; }
                else if (_rawPad > 0)
                {
                    if (_rawPadSticky)
                    {
                        if (playerControl && !mapChange) { _rawPad = 0; _rawPadSticky = false; }
                    }
                    else _rawPad = Math.Max(0, _rawPad - ticks);
                }
                // a walked exit: the fade handed back, the map changes a moment later, the walker goes with the player
                // (settled one update on, when a battle's level is known to be one)
                if (!sameRoom && _exit > 0) _carry = true;
                _level = level;
                if (!sameRoom)
                {
                    _armed = false;
                    _entry = EntryTicks;
                    _walkIn = !battle && _sinceControl <= WalkInReach ? WalkInTicks : 0;
                }
                if (battle)
                {
                    _pending = 0; _exit = 0; _carry = false; _walkIn = 0; _sinceControl = NoControlLong;
                    return false;
                }
                if (playerControl && !mapChange) { _sinceControl = 0; _walkIn = 0; }
                else if (_sinceControl < NoControlLong) _sinceControl += ticks;
                if (sameRoom && !fading && _walkIn > 0) _walkIn = Math.Max(0, _walkIn - ticks);
                if (_carry) { _carry = false; _exit = 0; _on = true; }
                if (playerControl && !mapChange) { _on = true; _armed = true; _pending = 0; _exit = 0; _cut = false; }
                else if (_on && !_armed && !mapChange && sameRoom)
                {
                    // the room's entry: its fade-in and its camera cut are no scene, however long the walk-in
                    if (fading) _entry = EntryTicks;
                    else if ((_entry -= ticks) <= 0) { _entry = 0; _armed = true; }
                    _pending = 0;
                }
                else if (_on && _armed && !mapChange && sameRoom)
                {
                    if (_pending > 0)
                    {
                        if (cut) _cut = true;
                        // a fade that ends before the confirm expires was no scene (a talk begun on the fade's
                        // tail); a cut counts from its onset, fade or not
                        if (!_cut && !fading) _pending = 0;
                        else
                        {
                            _pending -= ticks;
                            if (_pending <= 0) { _pending = 0; _on = false; _exit = _cut ? 0 : ExitTicks; }
                        }
                    }
                    else if (IsScene(playerControl, cut, fading)) { _pending = ConfirmTicks; _cut = cut; }
                }
                else if (!_on && _exit > 0 && sameRoom && !mapChange) _exit = cut ? 0 : _exit - ticks;
                else _pending = 0;
                return _on;
            }

            public void Reset()
            {
                _on = false; _armed = false; _cut = false; _carry = false;
                _pending = 0; _exit = 0; _entry = 0; _walkIn = 0; _sinceControl = NoControlLong; _level = "";
                _rawPad = 0; _rawPadSticky = false;
            }
        }
    }
}
