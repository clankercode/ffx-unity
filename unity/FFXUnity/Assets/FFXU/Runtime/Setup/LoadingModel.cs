#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.Setup
{
    /// <summary>One import the loading screen lists (a row of <c>ffxu_classic_recent</c>).</summary>
    [Serializable]
    public sealed class RecentImport
    {
        public long seq;
        public string kind = "", name = "", state = "";

        public bool Finished => state is "done" or "failed";

        /// <summary>The kind as a person reads it: map, map layers, character, weapon, object, motion.</summary>
        public string KindLabel => kind switch
        {
            "map" => "map",
            "map2d" => "map layers",
            "chr-motions" => "motion",
            "chr" when name.Length > 0 => name[0] switch
            {
                'c' => "character",
                'm' => "monster",
                'n' => "character",
                's' => "aeon",
                'w' => "weapon",
                'f' => "object",
                'k' => "skeleton",
                _ => "character",
            },
            _ => kind,
        };

        /// <summary>The game path, short: <c>/map/bsil/bsil02/</c> as <c>map/bsil/bsil02</c>, a model as <c>chr/w041</c>.</summary>
        public string Path => kind is "map" or "map2d" ? name.Trim('/') : "chr/" + name;
    }

    [Serializable]
    internal sealed class RecentImports { public RecentImport[] rows = Array.Empty<RecentImport>(); }

    /// <summary>
    /// What "Preparing the next area" lists for one wait: the imports asked since it began, the unfinished ones
    /// newest first, then the finished ones newest first, each group cut to what fits with an "and N more".
    /// </summary>
    public static class LoadingList
    {
        public readonly struct Lists
        {
            public readonly IReadOnlyList<RecentImport> Loading, Loaded;
            public readonly int MoreLoading, MoreLoaded;
            public Lists(IReadOnlyList<RecentImport> loading, int moreLoading, IReadOnlyList<RecentImport> loaded, int moreLoaded)
                => (Loading, MoreLoading, Loaded, MoreLoaded) = (loading, moreLoading, loaded, moreLoaded);
        }

        /// <param name="rows">The ring, oldest first.</param>
        /// <param name="since">The first sequence number of this wait (rows before it belong to earlier waits).</param>
        public static Lists Split(IReadOnlyList<RecentImport> rows, long since, int loadingRoom, int loadedRoom)
        {
            var loading = new List<RecentImport>();
            var loaded = new List<RecentImport>();
            int moreLoading = 0, moreLoaded = 0;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                if (row.seq < since) break;
                if (row.Finished) { if (loaded.Count < loadedRoom) loaded.Add(row); else moreLoaded++; }
                else if (loading.Count < loadingRoom) loading.Add(row);
                else moreLoading++;
            }
            return new Lists(loading, moreLoading, loaded, moreLoaded);
        }
    }

    /// <summary>The showcase's choice: a model the library already holds, and its name in the game's text when known.</summary>
    public static class ShowcasePicker
    {
        private static readonly char[] Kinds = { 'w', 'f' };
        /// <summary>
        /// The first of <paramref name="actors"/>' models that is loaded (per <paramref name="loaded"/>), weapons first,
        /// then objects; null when none is. People, monsters and aeons are not shown (the brief: a weapon, armour or object).
        /// </summary>
        public static Actor? Pick(IReadOnlyList<Actor> actors, Func<string, bool> loaded)
        {
            foreach (char kind in Kinds)
                foreach (var actor in actors)
                    if (actor.Model.Length > 1 && actor.Model[0] == kind && loaded(actor.Model)) return actor;
            return null;
        }

        /// <summary>
        /// The party member whose weapon <paramref name="weapon"/> is: the actor it is bound to is <c>c00N</c>, member
        /// N - 1. -1 when the weapon is not a party member's.
        /// </summary>
        public static int Owner(Actor weapon, IReadOnlyList<Actor> actors)
        {
            if (weapon.Model.Length == 0 || weapon.Model[0] != 'w' || weapon.Parent < 0) return -1;
            foreach (var actor in actors)
                if (actor.Slot == weapon.Parent && actor.Model.Length == 4 && actor.Model[0] == 'c'
                    && int.TryParse(actor.Model.Substring(1), out int number) && number is >= 1 and <= 18)
                    return number - 1;
            return -1;
        }
    }
}
