#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B108 (building on lane B99): one shared rule for "a character and everything it holds" (weapons and other
    /// held props bound through <see cref="Actor.Parent"/> chains). Used by battle target outlines, battle body
    /// picking, field hover/click, and CTB avatars so a character and its held gear are always grouped consistently.
    /// </summary>
    public static class ActorGroup
    {
        /// <summary>Most links followed from a held prop/weapon to its holder (a prop on a prop on a character).</summary>
        public const int MaxHoldDepth = 8;

        /// <summary>
        /// For before/after checks and cost benchmarks (<c>--no-weapon-group</c>): disables grouping held actors with
        /// their holder (each slot keeps only its own renderers). Off by default (grouping enabled).
        /// </summary>
        internal static bool Disabled = GameSettings.Flag("no-weapon-group");

        /// <summary>
        /// The character that holds <paramref name="slot"/>. Follows <see cref="Actor.Parent"/> up to
        /// <see cref="MaxHoldDepth"/> steps to the root holder; returns <paramref name="slot"/> itself when nothing
        /// holds it, or -1 when <paramref name="slot"/> is not present in <paramref name="actors"/>. A missing parent
        /// stops at the last actor found; a cycle returns <paramref name="slot"/> symmetrically so neither actor claims
        /// the other.
        /// </summary>
        public static int HolderOf(IReadOnlyList<Actor>? actors, int slot) =>
            HolderOf(actors, slot, null);

        /// <summary>
        /// Battle-aware variant of <see cref="HolderOf(IReadOnlyList{Actor}?, int)"/>: when <paramref name="battle"/>
        /// is active, any slot that belongs to its own <see cref="UI.Battle.BattlerInfo"/> is treated as a root holder,
        /// so a multi-part boss part or grabbed party member bound via <c>MsBindChrToChr</c> (<see cref="Actor.Parent"/>)
        /// is never swallowed into another battler's group and keeps its own held weapons.
        /// </summary>
        public static int HolderOf(IReadOnlyList<Actor>? actors, int slot, UI.Battle.BattleView? battle)
        {
            if (actors == null || slot < 0) return -1;
            Actor? cur = FindActor(actors, slot);
            if (cur == null) return -1;
            bool inBattle = battle is { InBattle: true };
            if (inBattle && battle!.HasSlot(slot)) return slot;
            Span<int> seen = stackalloc int[MaxHoldDepth + 1];
            seen[0] = slot;
            int at = slot;
            for (int step = 0; step < MaxHoldDepth; step++)
            {
                int parent = cur.Parent;
                if (parent < 0 || parent == at) return at;
                for (int k = 0; k <= step; k++)
                    if (seen[k] == parent) return slot;
                Actor? next = FindActor(actors, parent);
                if (next == null) return at;
                cur = next;
                at = parent;
                seen[step + 1] = at;
                if (inBattle && battle!.HasSlot(at)) return at;
            }
            return at;
        }

        private static Actor? FindActor(IReadOnlyList<Actor> actors, int slot)
        {
            for (int i = 0; i < actors.Count; i++)
                if (actors[i].Slot == slot) return actors[i];
            return null;
        }

        /// <summary>Whether the actor in <paramref name="slot"/> is held by another actor.</summary>
        public static bool IsHeld(IReadOnlyList<Actor>? actors, int slot)
        {
            int holder = HolderOf(actors, slot);
            return holder >= 0 && holder != slot;
        }

        /// <summary>
        /// Appends the slots of every actor held by <paramref name="holderSlot"/> (directly or through intermediate
        /// held actors) to <paramref name="into"/> without clearing it. Allocation-free.
        /// </summary>
        public static void CollectHeldSlots(IReadOnlyList<Actor>? actors, int holderSlot, List<ushort> into) =>
            CollectHeldSlots(actors, holderSlot, into, null);

        /// <summary>
        /// Battle-aware variant of <see cref="CollectHeldSlots(IReadOnlyList{Actor}?, int, List{ushort})"/> that never
        /// claims another <see cref="UI.Battle.BattlerInfo"/> (or that battler's weapons) as a held prop.
        /// </summary>
        public static void CollectHeldSlots(IReadOnlyList<Actor>? actors, int holderSlot, List<ushort> into, UI.Battle.BattleView? battle)
        {
            if (actors == null || holderSlot < 0) return;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Parent >= 0 && a.Slot != holderSlot && HolderOf(actors, a.Slot, battle) == holderSlot)
                    into.Add(a.Slot);
            }
        }

        /// <summary>
        /// Appends the enabled, active renderers of <paramref name="slot"/> plus (unless <see cref="Disabled"/>) every
        /// actor bound to it in <paramref name="actors"/> to <paramref name="into"/>, skipping hidden or disabled
        /// renderers and inactive GameObjects. <paramref name="heldScratch"/> is cleared and reused (allocation-free).
        /// Returns true when at least one renderer was added.
        /// </summary>
        public static bool CollectRenderers(
            ushort slot,
            IReadOnlyList<Actor>? actors,
            List<Renderer> into,
            List<ushort> heldScratch,
            Func<ushort, IReadOnlyList<Renderer>?> partsOf)
        {
            int before = into.Count;
            AddVisibleRenderers(partsOf(slot), into);
            if (!Disabled && actors != null)
            {
                heldScratch.Clear();
                CollectHeldSlots(actors, slot, heldScratch);
                for (int i = 0; i < heldScratch.Count; i++)
                    AddVisibleRenderers(partsOf(heldScratch[i]), into);
            }
            return into.Count > before;
        }

        private static void AddVisibleRenderers(IReadOnlyList<Renderer>? renderers, List<Renderer> into)
        {
            if (renderers == null) return;
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r != null && r.enabled && r.gameObject.activeInHierarchy)
                    into.Add(r);
            }
        }
    }
}
