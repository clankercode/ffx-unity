// FFXU (lane B62, lua-mods): a mod's mod.toml.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace FFXU.Modding
{
    /// <summary>
    /// A mod's <c>mod.toml</c> (docs/modding.md): <c>id</c>, <c>name</c>, <c>version</c> and <c>api</c> are required;
    /// <c>entry</c> (default <c>main.lua</c>) and <c>enabled</c> (default true) are optional, and a <c>[settings]</c> table
    /// holds the mod's default settings. The id must be the mod's folder name.
    /// </summary>
    public sealed class ModManifest
    {
        /// <summary>The mod API this FFXU runs. A mod asking for a newer one is refused; older ones load.</summary>
        // Mod API numbers: 27 B399, 28 B421, 29 B415, 30 B431, 31 B432 (smart-autobattle), 32 B412 (capture-float),
        // 33 B449 (auto-sale-marks), 34 B445 (room-flags), 35 B422 (grant-party-window), 36 B457 (save-editor-4), 37 B436 (jecht-sphere-map),
        // 38 B483 (walk-model-mod), 39 B484 (save-editor-2), 40 B487 (mod-authors), 41 B473 (mods-requests-2: the region's arena fiends),
        // 42 B485 (jecht-sphere-ten: the story's sphere, the list row), 43-45 other lanes (43 B499 save-editor-3: the save's gear; B400 completionist, B517
        // soundtrack-toggle ...), 46 B516 (magic-urn-helper: the Magic Urn battles' live pick and outcome),
        // 47 B518 (save-editor-5: the save editor's blitzball players: ffxu.save.blitzball, blitz names in ffxu.data and three save_set_blitz_* cheats),
        // 48 B464 (autobattle-editor, in flight), 49 B400 (completionist: ffxu.progress),
        // 50 B506 (arena-helper: resizable windows, arena.names and the species/creation group names).
        // 51 B524 (auto-run-until: ffxu.loop, the field auto-run circle a mod drives, and loop_changed),
        // 52 B537 (arena-region-counts: ffxu.area_completion, an area by the completion rule; area_names
        // covers all thirteen areas),
        // 53 B564 (autorun-item-stop: ffxu.mix.item_names, every named item sorted for a picker),
        // 54 B580 (endgame-battle-ui: ffxu.cheats.clear_eternal_autolife),
        // 55 B575 (audit-small-fixes: ffxu.mods.enabled, whether another mod is on).
        // Reserved for the multiplayer lanes (2026-12-23, .scratch/mp-plan/PLAN.md section 2): 56 B595 mp-net (ffxu.net),
        // 57 B596 mp-bytes (ffxu.bytes/json/clock), 58 B597 mp-text-input (the text_input window item), 59 B599 mp-field-read,
        // 60 B600 mp-figures (ffxu.field.figure), 61 mp-battle-api, 62 mp-world-marks, 63 mp-encounters, 64 mp-overdrive,
        // 65 B609 mp-place (ffxu.state.place, place_changed). Tests pin CurrentApi with >=, so lanes
        // may land out of order; on a merge CurrentApi is the larger side.
        // 61 B611 (mp-battle-api: ffxu.battle_sync, battles shared with other players' games; shared_battle = true in mod.toml),
        // 62 B602 (mp-world-marks: ffxu.map_markers' player, ping and waypoint icons, heading, over_fog, ttl; ffxu.world).
        // 63 B614 (mp-encounters: shared_battle in mod.toml, ffxu.encounters, encounter_roll, ffxu.field.warp).
        // 66: ui-api66 (a window's spec checked whole, the ask rule, checkbox, choice, number, line, columns and sections that hold
        // items, ffxu.ui.confirm, ffxu.clipboard.set, both looks).
        // 67 menu-instant-select (ffxu.game_menu: the game's own menu that is up).
        // 68 mp-fiends-host (ffxu.field.floor, floor_nearest, floor_step; fiends for ffxu.field.figure).
        // 69 mp-scene-actors (ffxu.field.borrow_actor, pose_actor, set_leader_hidden).
        // 70 mp-autobattle-step-aside (autobattle_suspended and ffxu.autobattle.suspended, for every mod from API 31 on:
        // FFXU may now take a takeover away, so whoever can hold one can hear of it).
        // 71 B618 (mp-avatars-and-model-override: ffxu.field.override_leader_model, the story's people as members and figures;
        // owner, override and costumes in leader_model() for every mod from API 38 on).
        // 72 mp-full-avatar-roster (Yunalesca, Cid, Maester Kinoc and Botta as members and figures; 32 choices in a settings row).
        // 73 mp-duel-engine (ffxu.battle_sync's duels: start_duel, the duel_* calls, the duel event, opponent in read_start).
        public const int CurrentApi = 73;
        public const string FileName = "mod.toml", DefaultEntry = "main.lua";
        private static readonly Regex IdPattern = new Regex("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant);

        public string Id = "", Name = "", Version = "", Description = "", Entry = DefaultEntry;
        public int Api;
        public bool Enabled = true;
        /// <summary>API 40 (lane B487): who made the mod (<c>author</c> / <c>authors</c> in mod.toml), trimmed, no empty names.</summary>
        public string[] Authors = System.Array.Empty<string>();
        public const int MaxAuthors = 8, MaxAuthorLength = 60;
        /// <summary>True when mod.toml explicitly specified an entry script.</summary>
        public bool ExplicitEntry;
        /// <summary>API 2 (lane B91): ffxu.store is saved beside the user settings and read at the next start.</summary>
        public bool KeepStore;
        /// <summary>API 12 (lane B290): the mod asks for game-changing actions (<c>ffxu.cheats</c>). They still run only while
        /// Settings › Mods › "Allow cheat mods" is on.</summary>
        public bool Cheats;
        /// <summary>API 56 (lane B595): the mod asks for the network (<c>ffxu.net</c>). It gets it only while
        /// Settings › Mods › "Allow network mods" is on.</summary>
        public bool Net;
        /// <summary>API 61 (lane B611) and API 63 (lane B614): the mod asks to share battles with other players' games
        /// (<c>ffxu.battle_sync</c>, where a guest plays on the host's save) and to steer the game's battles together with
        /// them (<c>ffxu.encounters</c>, <c>ffxu.field.warp</c>). Only with <see cref="Net"/>, and it gets them only while
        /// Settings › Mods › "Allow network mods" is on.</summary>
        public bool SharedBattle;
        public Dictionary<string, object> Settings = new Dictionary<string, object>(StringComparer.Ordinal);

        /// <summary>Whether <paramref name="id"/> is a valid mod id (lowercase letters, digits, - and _; 64 at most).</summary>
        public static bool ValidId(string id) => id != null && IdPattern.IsMatch(id);

        /// <summary>Reads <paramref name="text"/>; null and <paramref name="error"/> when it is not a usable manifest for the
        /// mod in folder <paramref name="folderName"/> (null skips the folder check).</summary>
        public static ModManifest Parse(string text, string folderName, out string error)
        {
            Dictionary<string, object> toml;
            try { toml = MiniToml.Parse(text); }
            catch (MiniToml.ParseError e) { error = "mod.toml " + e.Message; return null; }
            var m = new ModManifest();
            error = Text(toml, "id", ref m.Id) ?? Text(toml, "name", ref m.Name) ?? Text(toml, "version", ref m.Version);
            if (error != null) return null;
            if (!ValidId(m.Id)) { error = $"mod.toml: id '{m.Id}' must be lowercase letters, digits, - or _ (64 at most)"; return null; }
            if (folderName != null && m.Id != folderName) { error = $"mod.toml: id '{m.Id}' must be the folder's name ('{folderName}')"; return null; }
            if (!toml.TryGetValue("api", out var api)) { error = "mod.toml: 'api' is missing (this FFXU runs mod API " + CurrentApi + ")"; return null; }
            if (api is not long apiNumber) { error = "mod.toml: 'api' must be a whole number"; return null; }
            if (apiNumber > CurrentApi) { error = $"mod.toml: the mod needs mod API {apiNumber}; this FFXU runs API {CurrentApi}"; return null; }
            if (apiNumber < 1) { error = $"mod.toml: api {apiNumber} is not a mod API (the first is 1)"; return null; }
            m.Api = (int)apiNumber;
            if (toml.TryGetValue("description", out var desc))
            {
                if (desc is not string descText) { error = "mod.toml: 'description' must be text in quotes"; return null; }
                m.Description = CleanDescription(descText);
            }
            if (toml.TryGetValue("entry", out var entry))
            {
                if (entry is not string entryText || entryText.Length == 0) { error = "mod.toml: 'entry' must be a file name in quotes"; return null; }
                m.Entry = entryText;
                m.ExplicitEntry = true;
            }
            if (!SafeScriptPath(m.Entry)) { error = $"mod.toml: entry '{m.Entry}' must be a .lua file inside the mod's folder"; return null; }
            if (toml.TryGetValue("enabled", out var enabled))
            {
                if (enabled is not bool on) { error = "mod.toml: 'enabled' must be true or false"; return null; }
                m.Enabled = on;
            }
            if (toml.TryGetValue("keep_store", out var keep))
            {
                if (keep is not bool keepOn) { error = "mod.toml: 'keep_store' must be true or false"; return null; }
                m.KeepStore = keepOn;
            }
            if (toml.TryGetValue("cheats", out var cheats))
            {
                if (cheats is not bool cheatsOn) { error = "mod.toml: 'cheats' must be true or false"; return null; }
                m.Cheats = cheatsOn;
            }
            if (toml.TryGetValue("net", out var net))
            {
                if (net is not bool netOn) { error = "mod.toml: 'net' must be true or false"; return null; }
                m.Net = netOn;
            }
            if (toml.TryGetValue("shared_battle", out var shared))
            {
                if (shared is not bool sharedOn) { error = "mod.toml: 'shared_battle' must be true or false"; return null; }
                if (sharedOn && !m.Net) { error = "mod.toml: 'shared_battle' needs net = true"; return null; }
                m.SharedBattle = sharedOn;
            }
            m.Authors = ReadAuthors(toml, strict: true, out error);
            if (error != null) return null;
            if (toml.TryGetValue("settings", out var settings))
            {
                if (settings is not Dictionary<string, object> table) { error = "mod.toml: 'settings' must be a [settings] table"; return null; }
                m.Settings = table;
            }
            return m;
        }

        /// <summary>Reads a minimal ffx-rust / FFX Studio file-mod <c>mod.toml</c> (where id/version/api may be omitted;
        /// used only for folders with game files and no Lua entry script).</summary>
        public static ModManifest ParseFileMod(string text, string folderName, out string error)
        {
            Dictionary<string, object> toml;
            try { toml = MiniToml.Parse(text); }
            catch (MiniToml.ParseError e) { error = "mod.toml " + e.Message; return null; }
            if (toml.ContainsKey("entry"))
            {
                error = "mod.toml: declares 'entry' but failed standard manifest validation";
                return null;
            }
            if (toml.TryGetValue("api", out var apiObj))
            {
                if (apiObj is not long apiNumber) { error = "mod.toml: 'api' must be a whole number"; return null; }
                if (apiNumber > CurrentApi) { error = $"mod.toml: the mod needs mod API {apiNumber}; this FFXU runs API {CurrentApi}"; return null; }
                if (apiNumber < 1) { error = $"mod.toml: api {apiNumber} is not a mod API (the first is 1)"; return null; }
            }
            var m = new ModManifest { Id = folderName ?? "", Name = folderName ?? "", Version = "", Api = 1, Enabled = true };
            if (toml.TryGetValue("id", out var idObj))
            {
                if (idObj is not string idText || idText.Trim().Length == 0 || idText.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
                { error = "mod.toml: invalid 'id'"; return null; }
                m.Id = idText.Trim();
            }
            if (toml.TryGetValue("name", out var nameObj) && nameObj is string nameText && nameText.Trim().Length > 0)
                m.Name = nameText.Trim();
            if (toml.TryGetValue("version", out var verObj) && verObj is string verText)
                m.Version = verText.Trim();
            if (toml.TryGetValue("description", out var descObj) && descObj is string descStr)
                m.Description = CleanDescription(descStr);
            if (toml.TryGetValue("enabled", out var enObj))
            {
                if (enObj is not bool on) { error = "mod.toml: 'enabled' must be true or false"; return null; }
                m.Enabled = on;
            }
            m.Authors = ReadAuthors(toml, strict: false, out _);
            error = null;
            return m;
        }

        /// <summary><c>authors = ["A", "B"]</c> (ffx-rust's form) plus <c>author = "A"</c>, as a clean list. Strict: a wrong type is
        /// an error; lenient: a wrong type is ignored. A plain string for <c>authors</c> is refused in strict mode because
        /// ffx-rust's own parse of the same file would fail on it.</summary>
        internal static string[] ReadAuthors(Dictionary<string, object> toml, bool strict, out string error)
        {
            error = null;
            var names = new List<string>();
            if (toml.TryGetValue("authors", out var many))
            {
                if (many is List<object> list)
                {
                    foreach (var item in list)
                    {
                        if (item is string text) AddAuthor(names, text);
                        else if (strict) { error = "mod.toml: 'authors' must be a list of names in quotes, like authors = [\"A\", \"B\"]"; return null; }
                    }
                }
                else if (strict)
                {
                    error = "mod.toml: 'authors' must be a list of names in quotes, like authors = [\"A\", \"B\"] (use author = \"A\" for one name)";
                    return null;
                }
            }
            if (toml.TryGetValue("author", out var one))
            {
                if (one is string oneText) AddAuthor(names, oneText);
                else if (strict) { error = "mod.toml: 'author' must be a name in quotes"; return null; }
            }
            return names.ToArray();
        }

        private static void AddAuthor(List<string> names, string raw)
        {
            string name = raw.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (name.Length == 0 || names.Count >= MaxAuthors) return;
            if (name.Length > MaxAuthorLength) name = name.Substring(0, MaxAuthorLength - 1).TrimEnd() + "…"; // a cut name says so
            if (!names.Contains(name)) names.Add(name);
        }

        /// <summary>"by A, B" for a card, or "" for no author.</summary>
        public static string ByLine(IReadOnlyList<string> authors) => authors == null || authors.Count == 0 ? "" : "by " + string.Join(", ", authors);

        private static string CleanDescription(string raw)
        {
            string trimmed = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return trimmed.Length > 200 ? trimmed.Substring(0, 200) : trimmed;
        }

        private static string Text(Dictionary<string, object> toml, string key, ref string into)
        {
            if (!toml.TryGetValue(key, out var value)) return $"mod.toml: '{key}' is missing";
            if (value is not string text || text.Trim().Length == 0) return $"mod.toml: '{key}' must be text in quotes";
            into = text.Trim();
            return null;
        }

        /// <summary>A relative path to a .lua file that stays inside the mod's folder (no rooted path, no "..").</summary>
        public static bool SafeScriptPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".lua", StringComparison.Ordinal) || path.Length > 200) return false;
            if (Path.IsPathRooted(path) || path.StartsWith("/") || path.StartsWith("\\") || path.Contains(":")) return false;
            foreach (var part in path.Split('/', '\\'))
                if (part.Length == 0 || part == "." || part == "..") return false;
            return true;
        }
    }
}
