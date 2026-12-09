#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Pure presentation and filtering model for the character &amp; aeon rename menu
    /// (targets <c>0..=17</c>: Tidus, party members, guest Seymour, and all 10 aeons).
    /// </summary>
    internal static class CharacterRenameModel
    {
        internal const int CharacterCount = 18;
        internal const int FirstAeonTarget = 8;
        internal const int SeymourTarget = 7;

        internal static readonly string[] CanonicalFallbackNames =
        {
            "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour",
            "Valefor", "Ifrit", "Ixion", "Shiva", "Bahamut", "Anima", "Yojimbo",
            "Cindy", "Sandy", "Mindy",
        };

        internal sealed class Row
        {
            internal readonly int Target;
            internal readonly CharRenameEntry Entry;
            internal readonly string CurrentName;
            internal readonly string DefaultName;
            internal readonly bool IsAeon;
            internal readonly bool IsCustom;
            internal readonly bool InParty;
            internal readonly bool HasJoined;
            internal readonly string Subtitle;
            internal readonly string Badge;

            internal Row(
                int target,
                CharRenameEntry entry,
                string currentName,
                string defaultName,
                bool isAeon,
                bool isCustom,
                bool inParty,
                bool hasJoined,
                string subtitle,
                string badge)
            {
                Target = target;
                Entry = entry;
                CurrentName = currentName;
                DefaultName = defaultName;
                IsAeon = isAeon;
                IsCustom = isCustom;
                InParty = inParty;
                HasJoined = hasJoined;
                Subtitle = subtitle;
                Badge = badge;
            }
        }

        internal sealed class Listing
        {
            internal readonly List<Row> Rows = new();
            internal int PartyCount;
            internal int AeonCount;
            internal int TotalCount;
        }

        internal static bool IsUnlocked(CharRenameEntry? entry)
        {
            if (entry == null) return false;
            return entry.target == 0 || entry.in_party || entry.has_joined;
        }

        internal static string FallbackName(int target) =>
            target >= 0 && target < CanonicalFallbackNames.Length
                ? CanonicalFallbackNames[target]
                : $"Character #{target}";

        internal static Listing Build(CharRenameCatalog? catalog, bool showAll)
        {
            var listing = new Listing();
            var entries = catalog?.entries;
            if (entries == null || entries.Length == 0) return listing;

            listing.TotalCount = entries.Length;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantAeon = pass == 1;
                for (int i = 0; i < entries.Length; i++)
                {
                    var e = entries[i];
                    if (e == null) continue;
                    bool isAeon = e.is_aeon || e.target >= FirstAeonTarget;
                    if (isAeon != wantAeon) continue;
                    if (!showAll && !IsUnlocked(e)) continue;

                    string fallback = FallbackName(e.target);
                    string defName = !string.IsNullOrWhiteSpace(e.default_name) ? e.default_name : fallback;
                    string curName = !string.IsNullOrWhiteSpace(e.current_name) ? e.current_name : defName;
                    bool isCustom = !e.is_default && !string.Equals(curName, defName, StringComparison.Ordinal);
                    string subtitle = isCustom ? $"Default: {defName}" : "";
                    string badge = FormatBadge(e.target, isAeon, e.in_party, e.has_joined);

                    listing.Rows.Add(new Row(
                        e.target, e, curName, defName, isAeon, isCustom,
                        e.in_party, e.has_joined, subtitle, badge));
                    if (isAeon) listing.AeonCount++;
                    else listing.PartyCount++;
                }
            }
            return listing;
        }

        internal static string FormatBadge(int target, bool isAeon, bool inParty, bool hasJoined)
        {
            if (isAeon) return (inParty || hasJoined) ? "Aeon" : "Not unlocked";
            if (target == SeymourTarget) return inParty ? "Guest" : (hasJoined ? "Guest · Away" : "Not joined");
            if (inParty) return "In party";
            if (hasJoined) return "Away";
            return target == 0 ? "Party" : "Not joined";
        }

        internal static string FilterButtonLabel(bool showAll, int shownCount, int totalCount)
        {
            int total = totalCount > 0 ? totalCount : CharacterCount;
            return showAll
                ? $"Showing all ({total})  ·  Joined only"
                : $"Joined ({shownCount}/{total})  ·  Show all";
        }

        internal static string RenamedNotice(CharRenameEntry entry, string newName)
        {
            string fallback = FallbackName(entry.target);
            string defName = !string.IsNullOrWhiteSpace(entry.default_name) ? entry.default_name : fallback;
            string effective = string.IsNullOrWhiteSpace(newName) ? defName : newName;
            return string.Equals(effective, defName, StringComparison.Ordinal)
                ? $"Restored {defName}'s default name."
                : $"Renamed {defName} to {effective}.";
        }
    }
}
