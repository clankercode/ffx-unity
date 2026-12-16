// FFXU (lane B431, ability-unlearn): the actions mods add to Triangle › Abilities (ffxu.abilities.page_action, mod
// API 30), filled by the mod loader. The page knows nothing else about mods, as with ModActions and ModsPage.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>What a page action is asked about: the shown party member and the ability under the cursor.</summary>
    public readonly struct AbilityPageSelection
    {
        /// <summary>Party member 0..6 (the page's member), or -1 for none.</summary>
        public readonly int Chr;
        /// <summary>The command id under the cursor (0x3000..), or 0 for none.</summary>
        public readonly int Cmd;
        /// <summary>The ability's name in the game's text and the player's language ("" when unknown).</summary>
        public readonly string Name;
        /// <summary>The rules allow the action now (for Unlearn: learned, and none of the refusal classes).</summary>
        public readonly bool Allowed;
        /// <summary>Why the action is refused ("" when <see cref="Allowed"/>).</summary>
        public readonly string Refused;

        public AbilityPageSelection(int chr, int cmd, string name, bool allowed, string refused)
        {
            Chr = chr;
            Cmd = cmd;
            Name = name ?? "";
            Allowed = allowed;
            Refused = refused ?? "";
        }

        public bool Valid => Chr >= 0 && Cmd > 0;
    }

    /// <summary>One action a mod put on Triangle › Abilities (<c>ffxu.abilities.page_action</c>).</summary>
    public sealed class AbilityPageAction
    {
        public string ModId = "", ModName = "", Label = "", Description = "";
        /// <summary>A cheat action: greyed while "Allow cheat mods" is off (the Mods page's rule).</summary>
        public bool Cheats;
        /// <summary>The rules' answer for a row (main thread); null answers "allowed, no name".</summary>
        public Func<int, int, AbilityPageSelection>? Check;
        /// <summary>Runs the action on a row (main thread). Null when it ran, else why not.</summary>
        public Func<AbilityPageSelection, string?> Run = _ => null;
    }

    /// <summary>
    /// The Abilities page's mod actions: the first one is drawn as a footer button with its own key (Z / pad Square by
    /// default, the Controls page's "ability-action") and a confirm press. The loader (the <c>FFXU.Modding</c> assembly)
    /// sets them; main thread only.
    /// </summary>
    public static class AbilityPageActions
    {
        private static readonly List<AbilityPageAction> List = new List<AbilityPageAction>();
        public static IReadOnlyList<AbilityPageAction> Actions => List;
        /// <summary>Goes up when the actions change, when cheats are switched, or when an action's answer changes what
        /// the rows say (an open page asks again).</summary>
        public static int Version { get; private set; }
        /// <summary>"Allow cheat mods" as the loader last saw it.</summary>
        public static bool CheatsAllowed { get; private set; }

        /// <summary>Replaces every action (null or empty: none).</summary>
        public static void Set(IEnumerable<AbilityPageAction>? actions, bool cheatsAllowed)
        {
            List.Clear();
            if (actions != null)
                foreach (var a in actions)
                    if (a != null && a.Label.Length > 0) List.Add(a);
            CheatsAllowed = cheatsAllowed;
            Version++;
        }

        /// <summary>The rows' answers may have changed (an edit ran): an open page asks again.</summary>
        public static void Touch() => Version++;

        /// <summary>The action the page shows, or null.</summary>
        public static AbilityPageAction? Current => List.Count > 0 ? List[0] : null;

        /// <summary>Tests: back to nothing.</summary>
        internal static void ResetForTest() { List.Clear(); CheatsAllowed = false; Version++; }
    }
}
