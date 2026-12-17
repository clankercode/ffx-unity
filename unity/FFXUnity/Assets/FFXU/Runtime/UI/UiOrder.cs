using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B123 (menu-open): the game UI root's paint order, kept without moving a big tree. In UI Toolkit later siblings
    /// paint on top, and moving an element (<c>BringToFront</c>, <c>PlaceBehind</c>, a remove and re-add) rebuilds the
    /// render data of its whole subtree in the next repaint. The Esc menu's layer holds every page of the menu, Settings
    /// included: moving it to the front at its first open cost 9-11 ms of <c>UIElementsRepaintPanels</c> and 3-8 ms of
    /// scripts in the open frame on test-box (every build from 025 to 076; 024, before <c>KeepMenuAbove</c>, opened in 0.7 ms).
    /// <para>
    /// So the root has two tiers. Front layers (<see cref="FrontNames"/>: the Esc menu, its Saves page and toast, the boot
    /// curtain, the bug report, the developer panels) are listed here and marked with <see cref="MarkFront"/> where they are
    /// built, and are never moved for order's sake. Anything else that lands after the Esc menu's layer (a battle pop, a
    /// target mark, a screen built late) is a latecomer: <see cref="AddUnderFront"/> / <see cref="PlaceUnderFront"/> place it
    /// behind the front tier on creation, and <see cref="Settle"/> moves any other latecomer behind the anchor, costing only
    /// that small element's own render data. A front layer that must come over another front layer at its own open (a
    /// developer panel over another) uses <see cref="Forward"/>, which moves nothing when it is already on top.
    /// </para>
    /// <para>
    /// One layer leaves its place under the game's UI for a time (lane B478): a float word that outlives its battle must
    /// be read while the battle results are up, and their glass paints over everything under the game's UI tier. So the
    /// mod HUD layer goes just over the results' backdrop (<see cref="PlaceOverResults"/>) while such a word plays, still
    /// under the safe area and the front tier, and <see cref="PlaceUnderGameUi"/> puts it back when the word has ended.
    /// </para>
    /// </summary>
    internal static class UiOrder
    {
        private static readonly ConditionalWeakTable<VisualElement, object> Fronts = new ConditionalWeakTable<VisualElement, object>();
        private static readonly object Mark = new object();

        /// <summary>Safe-area layer that hosts modal in-battle game windows such as Scan, above every battle overlay and feedback pop.</summary>
        internal const string ScanLayerName = "battle-scan-safe";
        /// <summary>Full-screen modal layer for <see cref="NameEntryView"/>.</summary>
        internal const string NameEntryLayerName = "name-entry-layer";
        /// <summary>Safe-area layer for API 17 <c>show = "password"</c> mod windows sitting beside the airship password dialog.</summary>
        internal const string PasswordOverlayLayerName = "mod-windows-password";
        /// <summary>Safe-area layer for API 18 <c>show = "sphere"</c> mod windows (lane B365), while the compilation sphere's own screen is up:
        /// under the front tier (the Esc menu, toasts), above the game's own save panel and its dimmer.</summary>
        internal const string SphereOverlayLayerName = "mod-windows-sphere";
        /// <summary>Safe-area layer for API 35 <c>show = "pc_menu"</c> mod windows (lane B422) over FFXU's Esc menu: a front layer,
        /// right above the Esc menu's own and under the saves page, toasts and the rest of the front tier.</summary>
        internal const string PcOverlayLayerName = "mod-windows-pc";
        /// <summary>Safe-area layer for the mod windows the player is working in while in battle (B464 review): right over the
        /// game's UI tier, so the battle HUD (the party panel, the command menu) does not paint over them; under battle
        /// feedback, Scan, name entry, the Esc menu, toasts and the bug report.</summary>
        internal const string OverHudLayerName = "mod-windows-over-hud";
        /// <summary>The same for <c>area = "full"</c> mod windows (the whole screen, not the safe area), under the safe-area one.</summary>
        internal const string OverHudFullLayerName = "mod-windows-over-hud-full";

        /// <summary>
        /// Every front-tier layer on the game UI root, in one place. Elements with these names (or marked with
        /// <see cref="MarkFront"/>) stay in the front tier and are never moved behind the Esc menu by <see cref="Settle"/>.
        /// </summary>
        internal static readonly HashSet<string> FrontNames = new HashSet<string>
        {
            "game-stopped-layer", // GameStoppedView (lane B220: stopped-game recovery screen)
            "pause-layer",       // PauseView (Esc menu)
            "saves-layer",       // AnywhereLoadView (Saves page and confirm prompts)
            "char-rename-layer", // CharacterRenameView (Rename characters page)
            "save-notice-safe",     // Ui._noticeLayer (save toast and F7 look toast)
            "opening",              // OpeningView (boot curtain)
            "intro-skip-hint-safe", // IntroSkipHintView (lane B323: intro/FMV skip hint, over boot curtain during notice)
            "pc-report-layer",   // BugReports (Insert)
            "atel-view-layer",   // AtelView
            "launcher-layer",    // DebugLauncher
            "room-graph-layer",  // RoomGraphView
            "test-helper-layer", // TestHelper
            "operations-layer",  // OperationsMenu (F9)
            "mod-windows-pc",    // ModWindows' API 35 layer over the Esc menu (lane B422; PcOverlayLayerName)
        };

        /// <summary>
        /// Game-UI layers that sit above FFXU and mod overlays (monster HP bars, follow labels, mod windows):
        /// battle results backdrop and the game's safe area (battle HUD/menus, field menus, shops, game messages).
        /// </summary>
        private static bool IsGameUiAnchor(VisualElement e) =>
            e != null && (e.name == "battle-results-backdrop" || e.name == SafeArea.Name);

        /// <summary>
        /// Modal game windows (Scan) that sit above both FFXU/mod overlays and floating battle feedback
        /// (damage pops, target marks), while remaining below the front tier (Esc menu, toasts, bug report).
        /// </summary>
        internal static bool IsModalGameWindow(VisualElement e) =>
            e != null && e.name == ScanLayerName;

        /// <summary>Marks a layer of the root's front tier: <see cref="Settle"/> never moves it.</summary>
        internal static VisualElement MarkFront(VisualElement e)
        {
            if (e != null && !Fronts.TryGetValue(e, out _)) Fronts.Add(e, Mark);
            return e;
        }

        internal static bool IsFront(VisualElement e) =>
            e != null && (Fronts.TryGetValue(e, out _) || (!string.IsNullOrEmpty(e.name) && FrontNames.Contains(e.name)));

        /// <summary>
        /// Adds a front layer to the root, after everything (it paints over all that is there), marked front. For layers
        /// built late (a developer panel at its first open, the bug report at its warm-up).
        /// </summary>
        internal static VisualElement AddFront(VisualElement root, VisualElement e)
        {
            MarkFront(e);
            root.Add(e);
            return e;
        }

        /// <summary>
        /// Adds an FFXU or mod overlay layer (floating monster HP bars, follow labels, mod windows) to
        /// <paramref name="root"/> under the game's UI tier (before the battle results backdrop and safe area),
        /// so Scan, battle windows, field menus, shops and game messages always draw on top of it.
        /// </summary>
        internal static VisualElement AddUnderGameUi(VisualElement root, VisualElement e)
        {
            if (root == null || e == null) return e;
            int at = FirstGameUiIndex(root);
            if (at >= 0) root.Insert(at, e);
            else AddUnderBattleModal(root, e);
            return e;
        }

        /// <summary>
        /// Moves an already-attached overlay layer just before the game's UI tier when it sits after it.
        /// </summary>
        internal static bool PlaceUnderGameUi(VisualElement e)
        {
            var root = e?.parent;
            if (root == null || IsFront(e) || IsModalGameWindow(e)) return false;
            int at = FirstGameUiIndex(root);
            if (at < 0) return PlaceUnderBattleModal(e);
            if (root.IndexOf(e) < at) return false;
            e.PlaceBehind(root[at]);
            return true;
        }

        /// <summary>
        /// B464 review: puts the two layers of the mod windows the player is working in (the full-screen one, then the
        /// safe-area one, so the latter paints over the former, as the mod layers under the game's UI are ordered) just over
        /// the game's UI tier: after the last of its anchors (the battle results backdrop and the safe area, where the battle
        /// HUD and menus are), so such a window draws over the battle HUD, and before everything that must stay over it
        /// (battle feedback, Scan, name entry, the Esc menu, toasts, the bug report). Both must be in the same root. Moves
        /// nothing when both are in place (the call is made each frame of a battle); false when the root has none of the
        /// game's UI in it, or the layers are not attached to the same root.
        /// </summary>
        internal static bool PlaceOverGameUi(VisualElement full, VisualElement safe)
        {
            var root = safe?.parent;
            if (root == null || full == null || full.parent != root) return false;
            int at = LastGameUiIndex(root);
            if (at < 0) return false;
            bool moved = false;
            if (root.IndexOf(full) != at + 1) { full.PlaceInFront(root[at]); moved = true; }
            if (root.IndexOf(safe) != root.IndexOf(full) + 1) { safe.PlaceInFront(full); moved = true; }
            return moved;
        }

        private static int LastGameUiIndex(VisualElement root)
        {
            int last = -1;
            for (int i = 0; i < root.childCount; i++)
                if (IsGameUiAnchor(root[i])) last = i;
            return last;
        }

        private static int FirstGameUiIndex(VisualElement root)
        {
            for (int i = 0; i < root.childCount; i++)
                if (IsGameUiAnchor(root[i])) return i;
            return -1;
        }

        /// <summary>
        /// Adds a battle feedback element (damage pops, target marks) to <paramref name="root"/> just behind the
        /// first modal battle game window (Scan) or front-tier layer, so it paints over the standing battle HUD while
        /// staying under Scan, the Esc menu, toasts, bug report and developer panels.
        /// </summary>
        internal static VisualElement AddUnderBattleModal(VisualElement root, VisualElement e)
        {
            if (root == null || e == null) return e;
            int first = FirstFeedbackCeilingIndex(root);
            if (first >= 0) root.Insert(first, e);
            else root.Add(e);
            return e;
        }

        /// <summary>
        /// Moves an already-attached battle feedback element just behind the first modal battle game window (Scan)
        /// or front-tier sibling when it landed after one.
        /// </summary>
        internal static bool PlaceUnderBattleModal(VisualElement e)
        {
            var root = e?.parent;
            if (root == null || IsFront(e) || IsModalGameWindow(e)) return false;
            int first = FirstFeedbackCeilingIndex(root);
            if (first < 0 || root.IndexOf(e) < first) return false;
            e.PlaceBehind(root[first]);
            return true;
        }

        private static int FirstFeedbackCeilingIndex(VisualElement root)
        {
            for (int i = 0; i < root.childCount; i++)
                if (IsModalGameWindow(root[i]) || IsFront(root[i])) return i;
            return -1;
        }

        /// <summary>
        /// Adds a non-front overlay or full-screen modal (name entry) to <paramref name="root"/> just behind the
        /// first front-tier layer, so it paints over the game's UI while staying under the Esc menu, toasts, bug
        /// report and developer panels even before the menu is ever opened.
        /// </summary>
        internal static VisualElement AddUnderFront(VisualElement root, VisualElement e)
        {
            if (root == null || e == null) return e;
            int first = FirstFrontIndex(root);
            if (first >= 0) root.Insert(first, e);
            else root.Add(e);
            return e;
        }

        /// <summary>
        /// Moves an already-attached non-front element just behind the first front-tier sibling when it landed after one.
        /// </summary>
        internal static bool PlaceUnderFront(VisualElement e)
        {
            var root = e?.parent;
            if (root == null || IsFront(e)) return false;
            int first = FirstFrontIndex(root);
            if (first < 0 || root.IndexOf(e) < first) return false;
            e.PlaceBehind(root[first]);
            return true;
        }

        private static int FirstFrontIndex(VisualElement root)
        {
            for (int i = 0; i < root.childCount; i++)
                if (IsFront(root[i])) return i;
            return -1;
        }

        /// <summary>
        /// Puts every child of <paramref name="anchor"/>'s parent that comes after the anchor and is not a front layer (a
        /// latecomer) just behind the anchor, keeping the latecomers' own order. The anchor and every front layer keep their
        /// places; children before the anchor are not looked at. Moves nothing when the order is already right, which is every
        /// frame but the ones after a latecomer came; returns how many it moved.
        /// </summary>
        internal static int Settle(VisualElement anchor)
        {
            var root = anchor?.parent;
            if (root == null) return 0;
            int moved = 0;
            bool keepPasswordOverlay = anchor.name == NameEntryLayerName;
            for (int i = root.IndexOf(anchor) + 1; i < root.childCount; i++)
            {
                var child = root[i];
                if (IsFront(child)) continue;
                if (keepPasswordOverlay && child.name == PasswordOverlayLayerName) continue;
                child.PlaceBehind(anchor); // one small element: only its own render data is rebuilt
                moved++;
            }
            return moved;
        }

        /// <summary>
        /// Places <paramref name="e"/> immediately after <paramref name="anchor"/> within the same parent (above
        /// <paramref name="anchor"/>, without climbing over later front-tier layers). No-op when already ordered.
        /// </summary>
        internal static bool PlaceAfter(VisualElement e, VisualElement anchor)
        {
            var parent = e?.parent;
            if (parent == null || anchor == null || anchor.parent != parent || e == anchor) return false;
            int idx = parent.IndexOf(e);
            int anchorIdx = parent.IndexOf(anchor);
            if (idx == anchorIdx + 1) return false;
            e.PlaceInFront(anchor);
            return true;
        }

        /// <summary>
        /// Lane B478: moves layer <paramref name="e"/> just over the battle results backdrop, when it is not already
        /// after it: the results' glass paints over everything under the game's UI tier, and a word that plays on
        /// after its battle must be read over it. Still under the game's safe area and the front tier. False when the
        /// root has no backdrop yet, or nothing moved.
        /// </summary>
        internal static bool PlaceOverResults(VisualElement e)
        {
            var root = e?.parent;
            if (root == null) return false;
            VisualElement backdrop = null;
            for (int i = 0; i < root.childCount; i++)
                if (root[i].name == "battle-results-backdrop") { backdrop = root[i]; break; }
            if (backdrop == null) return false;
            int at = root.IndexOf(e);
            if (at < 0 || at > root.IndexOf(backdrop)) return false;
            return PlaceAfter(e, backdrop);
        }

        /// <summary>
        /// Brings a layer on top of its siblings only when it is not there already (a move rebuilds the subtree's render data;
        /// a layer that is already last costs nothing).
        /// </summary>
        internal static bool Forward(VisualElement e)
        {
            var parent = e?.parent;
            if (parent == null || parent.IndexOf(e) == parent.childCount - 1) return false;
            e.BringToFront();
            return true;
        }

        /// <summary>
        /// Brings <paramref name="e"/> to the front unless it is already last or immediately behind
        /// <paramref name="aboveName"/> at the end (so a boot curtain and the skip hint above it never ping-pong).
        /// </summary>
        internal static bool ForwardUnder(VisualElement e, string aboveName)
        {
            var parent = e?.parent;
            if (parent == null) return false;
            int last = parent.childCount - 1;
            int idx = parent.IndexOf(e);
            if (idx < 0 || idx == last) return false;
            if (parent[last].name == aboveName)
            {
                if (idx == last - 1) return false;
                e.PlaceBehind(parent[last]);
                return true;
            }
            e.BringToFront();
            return true;
        }
    }
}
