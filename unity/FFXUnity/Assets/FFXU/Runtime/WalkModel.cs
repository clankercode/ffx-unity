// FFXU (lane B483, walk-model-mod): who the player walks as in the field. The game's leader, its scripts and saves
// never change: the chosen party member's model is drawn on the leader's actor, posed from the game's Tidus skeleton
// through the canonical rig (the B302/B439 outfit path). Research and reasons: docs/modding.md (API 38) and the lane
// report.
#nullable enable
using System;
using System.Collections.Generic;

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

        /// <summary>A party member the leader can be drawn as: its standard field model and its HD (c10x) one.</summary>
        public readonly struct Member
        {
            public readonly string Id, Label, Standard, HighDetail;
            public Member(string id, string label, string standard, string highDetail)
            { Id = id; Label = label; Standard = standard; HighDetail = highDetail; }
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

        /// <summary>The members in the order the owner listed them (Tidus first: the story's own leader).</summary>
        public static readonly Member[] Members =
        {
            new Member("tidus", "Tidus", "c001", "c101"),
            new Member("yuna", "Yuna", "c002", "c102"),
            new Member("auron", "Auron", "c003", "c103"),
            new Member("wakka", "Wakka", "c005", "c105"),
            new Member("lulu", "Lulu", "c006", "c106"),
            new Member("kimahri", "Kimahri", "c004", "c104"),
            new Member("rikku", "Rikku", "c007", "c107"),
        };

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

        /// <summary>The chosen member's id (<see cref="Story"/> when none is chosen).</summary>
        public static string ChosenMember => _member;
        /// <summary>The chosen outfit's id ("" for the member's own FFX clothes).</summary>
        public static string ChosenOutfit => _outfit;
        /// <summary>Bumped on every change of the choice.</summary>
        public static int Revision => _revision;
        /// <summary>True when the leader is to be drawn as someone or something other than the story's own Tidus.</summary>
        public static bool Chosen => _member != Story || _outfit.Length != 0;
        /// <summary>The mod that made the choice (its stop puts the story's leader back), or null.</summary>
        public static string? Owner { get; private set; }

        // What the renderer did with the choice this frame (ffxu.field.leader_model() and the self-test read it).
        /// <summary>The leader's own game model (<c>c001</c>...), "" when there is no leader in a field room.</summary>
        public static string StoryModel { get; private set; } = "";
        /// <summary>The model drawn on the leader ("" when there is none).</summary>
        public static string ShownModel { get; private set; } = "";
        /// <summary>Why the choice is or is not drawn: off, shown, loading, story (a story leader or a cutscene), battle, minigame, no-rig.</summary>
        public static string Status { get; private set; } = StatusOff;
        /// <summary>Bumped whenever <see cref="StoryModel"/>, <see cref="ShownModel"/> or <see cref="Status"/> change.</summary>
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
        /// an unknown member or outfit. The choice is drawing only; nothing of it is saved by the game.
        /// </summary>
        public static bool TrySet(string? member, string? outfit, string? owner, out string error)
        {
            string m = string.IsNullOrEmpty(member) ? Story : member!.Trim().ToLowerInvariant();
            string o = string.IsNullOrEmpty(outfit) || string.Equals(outfit, "ffx", StringComparison.OrdinalIgnoreCase)
                ? "" : outfit!.Trim().ToLowerInvariant();
            int mi = MemberIndex(m);
            if (mi < 0) { error = $"no member '{m}' (tidus, yuna, auron, wakka, lulu, kimahri, rikku)"; return false; }
            if (o.Length != 0 && OutfitIndex(m, o) < 0) { error = $"{m} has no outfit '{o}'{OutfitList(m)}"; return false; }
            error = "";
            m = Members[mi].Id;
            Owner = m == Story && o.Length == 0 ? null : owner;
            if (m == _member && o == _outfit) return true;
            _member = m;
            _outfit = o;
            _revision++;
            return true;
        }

        private static string OutfitList(string member)
        {
            string list = "";
            foreach (var o in Outfits) if (o.Member == member) list += (list.Length == 0 ? " (" : ", ") + o.Id;
            return list.Length == 0 ? " (it has none)" : list + ")";
        }

        /// <summary>Puts the story's leader back (a mod that made the choice stopped).</summary>
        public static void Reset()
        {
            Owner = null;
            if (!Chosen) return;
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
            if (PartyCharacter(Members[mi].Standard) == PartyCharacter(gameModel)) return null;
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

        /// <summary>The model the current choice shows for <paramref name="gameModel"/> (see <see cref="VisualFor"/>).</summary>
        public static string? Visual(string gameModel, bool highDetailField, bool classic, bool x2Available, bool outfitFailed = false) =>
            Chosen ? VisualFor(gameModel, _member, _outfit, highDetailField, classic, x2Available, outfitFailed) : null;

        /// <summary>True when the current choice is an outfit that needs <c>FFX2_Data.vbf</c>.</summary>
        public static bool ChoiceNeedsX2
        {
            get { int oi = _outfit.Length == 0 ? -1 : OutfitIndex(_member, _outfit); return oi >= 0 && Outfits[oi].NeedsX2; }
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
        /// Review (B483): the party character a model draws: <see cref="PartyCharacter"/> for <c>c00N</c>/<c>c10N</c>,
        /// and the member's for an FFXU outfit (the wedding dress and FFX-2 Gunner are Yuna's, the FFX-2 Thief Rikku's),
        /// so an outfit walked on Tidus is another character as the member's own clothes are; 0 for any other model.
        /// </summary>
        public static int CharacterOf(string? model)
        {
            int n = PartyCharacter(model);
            if (n != 0 || string.IsNullOrEmpty(model)) return n;
            foreach (var o in Outfits)
            {
                if (!string.Equals(model, o.Standard, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(model, o.HighDetail, StringComparison.OrdinalIgnoreCase)) continue;
                int mi = MemberIndex(o.Member);
                return mi < 0 ? 0 : PartyCharacter(Members[mi].Standard);
            }
            return 0;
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

        /// <summary>
        /// Review (B483): a mini-game runs (the low byte of <c>ffxu_minigame_state</c> is not 0: the Jecht Shot,
        /// blitzball's and the booster's maps, game clocks, challenge loops, patrols, the conveyor, the lightning dodge).
        /// The choice is not drawn there, as in battle.
        /// </summary>
        public static bool IsMinigame(uint state) => (state & 0xff) != 0;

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

        /// <summary>For the tests: no choice and nothing reported.</summary>
        internal static void ResetForTest()
        {
            _member = Story;
            _outfit = "";
            Owner = null;
            _revision++;
            StoryModel = ShownModel = "";
            Status = StatusOff;
            ShownRevision++;
        }

        /// <summary>
        /// When the choice may be drawn. On while the player controls the leader; once control is lost (a talk, a chest, a
        /// cutscene), the first camera cut in the same room puts the story's Tidus back, so story scenes play with the
        /// game's own leader and the change is hidden by the cut. A room change keeps the state (the walk goes on in
        /// the next room). Never in battle (the battle draws the game's own party).
        /// </summary>
        public sealed class Gate
        {
            private bool _on;
            private string _level = "";

            public bool On => _on;

            /// <summary>
            /// One drawn frame: returns whether the choice applies to the leader now. A mini-game
            /// (<paramref name="minigame"/>) is treated as battle: never drawn, and the state is kept for after it.
            /// </summary>
            public bool Step(bool playerControl, bool battle, bool mapChange, bool cut, string level, bool minigame = false)
            {
                bool sameRoom = level == _level;
                _level = level;
                if (battle || minigame) return false;
                if (playerControl && !mapChange) _on = true;
                else if (!playerControl && cut && sameRoom && !mapChange) _on = false;
                return _on;
            }

            public void Reset() { _on = false; _level = ""; }
        }
    }
}
