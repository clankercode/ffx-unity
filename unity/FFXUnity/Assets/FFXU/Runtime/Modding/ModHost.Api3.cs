// FFXU (lane B134, enemy-editor): mod API version 3: ffxu.data (read monster records, register
// hot-reloadable file overrides inside the mod's folder).
using System;
using System.Collections.Generic;
using System.IO;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Maximum live file overrides one mod may hold at once (API 3).</summary>
        public const int MaxFileOverrides = 64;

        public sealed partial class Mod
        {
            internal readonly HashSet<string> FileOverrides = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>Adds API 3 (<c>ffxu.data</c>) to an API 3+ mod's sandbox before <c>ffxu</c> is locked.</summary>
        private void Api3(Mod m, Table ffxu)
        {
            var script = m.Script;
            var data = new Table(script);
            data.Set("monster", DynValue.NewCallback((c, a) => DataMonster(m, a), "monster"));
            data.Set("override_file", DynValue.NewCallback((c, a) => DataOverrideFile(m, a), "override_file"));
            data.Set("clear_override", DynValue.NewCallback((c, a) => DataClearOverride(m, a), "clear_override"));
            if (m.Manifest.Api >= 4) Api4(m, data); // lane B138
            if (m.Manifest.Api >= 29) Api29Data(m, data); // lane B415
            if (m.Manifest.Api >= 36) Api36Data(m, data); // lane B457
            if (m.Manifest.Api >= 47) Api47Data(m, data); // lane B518 (save-editor-5: blitzball)
            ffxu.Set("data", ReadOnly(m, data, "ffxu.data"));
        }

        private void StopApi3(Mod m)
        {
            if (m.FileOverrides.Count > 0)
            {
                _services.ClearFileOverrides(m.Id);
                m.FileOverrides.Clear();
            }
        }

        /// <summary>The steps one <c>ffxu.data.monster</c> read costs: it parses the monster file and up to six kernel
        /// tables natively (milliseconds, not microseconds), so a few reads use up <see cref="ModBudget.FreeSteps"/> and
        /// the call's wall-clock budget applies after that.</summary>
        public const long MonsterReadSteps = 4096;

        private DynValue DataMonster(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(MonsterReadSteps);
            double raw = a.AsType(0, "monster", DataType.Number).Number;
            if (double.IsNaN(raw) || double.IsInfinity(raw) || raw < 0 || raw > 1000 || raw != Math.Floor(raw))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("monster id must be a whole number 0..1000"));
            int id = (int)raw;
            string json = _services.ReadMonsterJson(id);
            if (string.IsNullOrEmpty(json))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"monster {id} is not available"));
            try
            {
                var root = JObject.Parse(json);
                var values = root["values"] as JObject;
                if (values == null)
                    return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("monster record has no values"));

                var script = m.Script;
                var top = new Table(script);
                top.Set("id", DynValue.NewNumber(root.Value<int?>("id") ?? id));
                top.Set("code", DynValue.NewString(root.Value<string>("code") ?? $"m{id:000}"));
                top.Set("model", DynValue.NewString(root.Value<string>("model") ?? ""));
                top.Set("name", DynValue.NewString(values.Value<string>("name") ?? ""));
                top.Set("scan", DynValue.NewString(values.Value<string>("scan") ?? ""));

                var stats = new Table(script);
                var elements = new Table(script);
                var statuses = new Table(script);
                var spoils = new Table(script);

                foreach (var prop in values.Properties())
                {
                    int dot = prop.Name.IndexOf('.');
                    if (dot <= 0) continue;
                    string group = prop.Name.Substring(0, dot);
                    string key = prop.Name.Substring(dot + 1);
                    DynValue val = prop.Value.Type == JTokenType.String
                        ? DynValue.NewString(prop.Value.Value<string>() ?? "")
                        : DynValue.NewNumber(prop.Value.Value<double>());
                    switch (group)
                    {
                        case "stats": stats.Set(key, val); break;
                        case "elements": elements.Set(key, val); break;
                        case "statuses": statuses.Set(key, val); break;
                        case "spoils": spoils.Set(key, val); break;
                    }
                }

                top.Set("stats", ReadOnly(m, stats, "monster.stats"));
                top.Set("elements", ReadOnly(m, elements, "monster.elements"));
                top.Set("statuses", ReadOnly(m, statuses, "monster.statuses"));
                top.Set("spoils", ReadOnly(m, spoils, "monster.spoils"));
                return ReadOnly(m, top, "monster");
            }
            catch (Exception e)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
            }
        }

        private DynValue DataOverrideFile(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(32);
            if (BattleArmed) return Answer(BattleSharing); // lane B611: the other games would not have the file
            string archivePath = a.AsType(0, "override_file", DataType.String).String;
            string relativePath = a.AsType(1, "override_file", DataType.String).String;

            string normArchive = NormalizeSafeRelative(archivePath, 260, lowercase: true, allowLeadingSlash: true);
            if (normArchive == null)
                return Answer("archive path must be a plain relative path (no '..' or drive letter)");

            string normRel = NormalizeSafeRelative(relativePath, 200, lowercase: false, allowLeadingSlash: false);
            if (normRel == null)
                return Answer("file path must be a relative path inside the mod's folder");

            if (!m.FileOverrides.Contains(normArchive) && m.FileOverrides.Count >= MaxFileOverrides)
                return Answer($"a mod registers {MaxFileOverrides} file overrides at most");

            string fullPath = Path.Combine(m.Folder, normRel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                return Answer($"{relativePath} is missing");
            if (!IsInsideFolder(m.Folder, fullPath))
                return Answer($"{relativePath}: points outside the mod's folder");

            string err = _services.RegisterFileOverride(m.Id, normArchive, fullPath);
            if (err != null) return Answer(err);
            m.FileOverrides.Add(normArchive);
            ForgetBattleHash(); // lane B611
            return DynValue.True;
        }

        private DynValue DataClearOverride(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(16);
            string archivePath = a.AsType(0, "clear_override", DataType.String).String;
            string normArchive = NormalizeSafeRelative(archivePath, 260, lowercase: true, allowLeadingSlash: true);
            if (normArchive == null) return DynValue.False;
            bool removed = m.FileOverrides.Remove(normArchive);
            bool cleared = _services.ClearFileOverride(m.Id, normArchive);
            ForgetBattleHash(); // lane B611
            return DynValue.NewBoolean(removed || cleared);
        }

        internal static string NormalizeSafeRelative(string path, int maxLen, bool lowercase, bool allowLeadingSlash)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (path.IndexOf('\0') >= 0) return null;
            string raw = path.Trim();
            if (raw.Length == 0 || raw.Contains(":") || Path.IsPathRooted(raw)) return null;
            if (!allowLeadingSlash && (raw[0] == '/' || raw[0] == '\\')) return null;
            string trimmed = raw.Replace('\\', '/');
            if (allowLeadingSlash) trimmed = trimmed.TrimStart('/');
            if (trimmed.Length == 0 || trimmed.Length > maxLen) return null;
            var parts = trimmed.Split('/');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length == 0 || parts[i] == "." || parts[i] == "..") return null;
            return lowercase ? trimmed.ToLowerInvariant() : trimmed;
        }
    }
}
