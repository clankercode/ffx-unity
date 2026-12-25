// FFXU (lane B91, lua-api-2): mod API version 2: windows built from Lua, key binds, more state, ffxu.store.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.UI.Battle;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- limits (docs/modding.md, "API version 2") ----------------------------------------------------------------
        public const int MaxWindows = 16, MaxItems = 48, MaxListRows = 64, ItemTextLength = 200, MaxKeys = 8;
        /// <summary>UI calls (<c>ffxu.ui.*</c>) a mod may make in one frame; past it the mod stops ("its UI budget").</summary>
        public const int UiCallsPerFrame = 300;
        /// <summary>ffxu.store: the most a mod keeps (its values' text, about), its entries and its depth.</summary>
        public const int StoreBytes = 64 * 1024, StoreEntries = 4096, StoreDepth = 8;
        /// <summary>An image: a .png inside the mod's folder of at most this many bytes and pixels per side.</summary>
        public const int ImageBytes = 1 << 20, MaxImagePixels = 1024;
        private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
        public const string StoreFileSuffix = ".store.json";
        /// <summary>Lane B272: first API version exposing <c>statuses</c>, <c>limit</c>, <c>limit_max</c> and <c>limit_bar</c> on battlers.</summary>
        internal const int BattleInfoApi = 11;
        private static readonly DynValue[] StatusDynValues = BuildStatusDynValues();

        private static DynValue[] BuildStatusDynValues()
        {
            var all = BattleStatuses.All;
            var arr = new DynValue[all.Length];
            for (int i = 0; i < all.Length; i++) arr[i] = DynValue.NewString(all[i].Id);
            return arr;
        }

        public sealed partial class Mod
        {
            /// <summary>Loaded from FFXU's own mods (StreamingAssets/mods), not the player's folder.</summary>
            public bool Bundled;
            /// <summary>The work its last call did, in budget steps (<see cref="ModBudget.Steps"/>), for the tests.</summary>
            public long BudgetSteps => Budget.Steps;
            /// <summary>Its windows now (for the tests and the self-test).</summary>
            public IReadOnlyList<ModWindow> OpenWindows => Windows;
            /// <summary>Its settings: mod.toml's [settings] with settings.toml over them.</summary>
            internal Dictionary<string, object> Settings;
            internal Table Store;
            internal Table Battlers, Enemies;
            internal readonly List<Table> BattlerTables = new List<Table>();
            internal readonly List<Table> BattlerStatusTables = new List<Table>();
            internal readonly List<ModBattler> PushedBattlers = new List<ModBattler>();
            internal readonly List<ModWindow> Windows = new List<ModWindow>();
            internal readonly List<string> Keys = new List<string>();
            internal int UiCalls, UiFrame = -1;
            internal bool EnemiesDirty;
        }

        private readonly List<ModWindow> _windows = new List<ModWindow>();
        private readonly Dictionary<string, Dictionary<object, object>> _kept = new Dictionary<string, Dictionary<object, object>>(StringComparer.Ordinal);
        private long _windowOrder;
        private int _frame;

        /// <summary>Every mod's windows, in the order they were opened (the view draws them).</summary>
        public IReadOnlyList<ModWindow> Windows => _windows;
        /// <summary>Goes up when a window is opened or closed (the view re-lists them).</summary>
        public int WindowsVersion { get; private set; }
        /// <summary>Where stores marked <c>keep_store = true</c> are written (null: kept only while FFXU runs).</summary>
        public string StoreFolder;

        /// <summary>A new frame: each mod's UI call count starts again (and per-mod telemetry ticks reset when active).</summary>
        public void BeginFrame()
        {
            _frame++;
            MarksFrame62(); // lane B602
            if (FFXU.Runtime.TelemetryProbe.Active)
            {
                for (int i = 0; i < _mods.Count; i++) _mods[i].FrameTicks = 0L;
            }
        }

        // ---- the sandbox's API 2 tables --------------------------------------------------------------------------------

        /// <summary>Adds API 2 to a mod's sandbox (an API 2 mod only), before its tables are made read-only.</summary>
        private void Api2(Mod m, Table ffxu, Table ui)
        {
            var script = m.Script;
            ui.Set("window", DynValue.NewCallback((c, a) => Window(m, a), "window"));
            ui.Set("set", DynValue.NewCallback((c, a) => SetItem(m, a), "set"));
            ui.Set("close", DynValue.NewCallback((c, a) => { UiCall(m, "close"); return DynValue.NewBoolean(Close(m, a.AsType(0, "close", DataType.String).String)); }, "close"));

            var keys = new Table(script);
            keys.Set("bind", DynValue.NewCallback((c, a) => BindKey(m, a), "bind"));
            ffxu.Set("keys", ReadOnly(m, keys, "ffxu.keys"));

            m.Store = new Table(script);
            if (!_kept.TryGetValue(m.Id, out var kept) && m.Manifest.KeepStore) kept = ReadStoreFile(m);
            if (kept != null) FillStore(m.Store, kept, script);
            ffxu.Set("store", DynValue.NewTable(m.Store));
        }

        /// <summary><c>ffxu.state.battlers</c> for every mod (lane B92 gave API 1 the battlers; lane B91 added HP, CTB,
        /// statuses, the turn and the screen position, one table for both); <c>ffxu.state.enemies</c> stays API 2.</summary>
        private void BattlersTables(Mod m)
        {
            m.Battlers = new Table(m.Script);
            m.State.Set("battlers", ReadOnly(m, m.Battlers, "ffxu.state.battlers"));
            if (m.Manifest.Api >= 2)
            {
                m.Enemies = new Table(m.Script);
                m.State.Set("enemies", ReadOnly(m, m.Enemies, "ffxu.state.enemies"));
            }
        }

        private void StopApi2(Mod m)
        {
            bool any = false;
            foreach (var w in m.Windows) { _windows.Remove(w); any = true; }
            m.Windows.Clear();
            if (any) WindowsVersion++;
            if (m.Keys.Count > 0) { _services.ReleaseKeys(m.Id); m.Keys.Clear(); }
            m.Store = null;
            m.Battlers = m.Enemies = null;
            m.BattlerTables.Clear();
            m.BattlerStatusTables.Clear();
            m.PushedBattlers.Clear();
        }

        private void UiCall(Mod m, string what)
        {
            if (m.UiFrame != _frame) { m.UiFrame = _frame; m.UiCalls = 0; }
            if (++m.UiCalls > UiCallsPerFrame)
                throw new ScriptRuntimeException($"ffxu.ui.{what}: more than {UiCallsPerFrame} UI calls this frame (its UI budget)") { Uncatchable = true };
        }

        // ---- ffxu.ui.window -----------------------------------------------------------------------------------------

        private static readonly string[] AnchorNames = { "top_left", "top", "top_right", "left", "center", "right", "bottom_left", "bottom", "bottom_right", "under_minimap" };
        private static readonly string[] KindNames = { "text", "row", "bar", "image", "button", "list", "space", "tabs", "section", "cards", "table", "flow", "text_input" };
        private static readonly string[] AlignNames = { "left", "center", "right" };
        private static readonly string[] WindowStyleNames = { "default", "blitz" };

        private readonly struct Where
        {
            private readonly string _a, _b;
            private readonly int _index;
            public Where(string fixedText) { _a = fixedText; _b = null; _index = 0; }
            public Where(int itemIndex) { _a = null; _b = null; _index = itemIndex; }
            public Where(string windowId, string itemId) { _a = windowId; _b = itemId; _index = -1; }
            public string Format() => _index > 0 ? $"ffxu.ui.window: item {_index}" : _index < 0 ? $"ffxu.ui.set('{_a}', '{_b}')" : _a;
        }

        private DynValue Window(Mod m, CallbackArguments a)
        {
            if (m.Manifest.Api >= UiApi) return Window66(m, a);
            UiCall(m, "window");
            string id = a.AsType(0, "window", DataType.String).String;
            if (id.Length == 0 || id.Length > 64) throw new ScriptRuntimeException("ffxu.ui.window: the id must be 1 to 64 characters");
            var spec = a.AsType(1, "window", DataType.Table).Table;
            ModWindow w = Find(m, id);
            bool added = w == null;
            if (added)
            {
                if (m.Windows.Count >= MaxWindows) throw new ScriptRuntimeException($"ffxu.ui.window: a mod has {MaxWindows} windows at most");
                w = new ModWindow { ModId = m.Id, Id = id, Order = ++_windowOrder };
            }
            ReadWindow(m, w, spec, added);
            if (added) { m.Windows.Add(w); _windows.Add(w); WindowsVersion++; }
            return DynValue.True;
        }

        private static ModWindow Find(Mod m, string id)
        {
            foreach (var w in m.Windows) if (w.Id == id) return w;
            return null;
        }

        private bool Close(Mod m, string id)
        {
            var w = Find(m, id);
            if (w == null) return false;
            m.Windows.Remove(w);
            _windows.Remove(w);
            WindowsVersion++;
            return true;
        }

        /// <summary>A window's own fields: its place, its size, its title and what its title bar does. At every API: at 66 the
        /// whole spec was checked first (ModHost.Api66.Window.cs), so nothing here refuses it.</summary>
        private void ReadFrame(Mod m, ModWindow w, Table spec, bool added)
        {
            bool tool = m.Manifest.Api >= UiApi && !spec.Get("preset").IsNil(); // the one preset there is
            var anchor = (ModAnchor)Choice(spec, "anchor", AnchorNames, (int)ModAnchor.TopRight, new Where("ffxu.ui.window"));
            string area = Text(spec, "area", "safe");
            if (area != "safe" && area != "full") throw new ScriptRuntimeException("ffxu.ui.window: area must be \"safe\" or \"full\"");
            float x = (float)Clamp(Number(spec, "x", 0), -4000, 4000), y = (float)Clamp(Number(spec, "y", 0), -4000, 4000);
            float width = (float)Clamp(Number(spec, "width", 0), 0, 1600), height = (float)Clamp(Number(spec, "height", 0), 0, 1200);
            var show = Show(spec, m.Manifest.Api);
            int follow = spec.Get("follow").IsNil() ? -1 : (int)Clamp(Number(spec, "follow", -1), -1, 31);
            var avoidVal = spec.Get("avoid_hud");
            bool avoidHud = avoidVal.IsNil() ? follow >= 0 : avoidVal.CastToBool();
            bool bare = m.Manifest.Api >= 10 && spec.Get("bare").CastToBool();
            var style = m.Manifest.Api >= 21
                ? (ModWindowStyle)Choice(spec, "style", WindowStyleNames, (int)ModWindowStyle.Default, new Where("ffxu.ui.window"))
                : ModWindowStyle.Default;
            string title = Clip(Text(spec, "title", ""), TitleLength);
            // Lane B395: collapsible is mod API 24 (23 is lane B396's), additive like `bare` (API 10) and `style`
            // (API 21). A mod on an older API that passes it gets the window it always had.
            bool collapsible = m.Manifest.Api >= 24 && !bare && title.Length > 0 && Asked(spec, "collapsible", tool);
            bool collapsed = collapsible && spec.Get("collapsed").CastToBool();
            // Lane B421 (API 28): draggable title bar, remembered drag_x/drag_y, max_height, and on_move callback.
            bool draggable = m.Manifest.Api >= 28 && !bare && follow < 0 && title.Length > 0 && Asked(spec, "draggable", tool);
            float maxHeight = m.Manifest.Api >= 28 ? (float)Clamp(Number(spec, "max_height", 0), 0, 1200) : 0f;
            var onMove = m.Manifest.Api >= 28 ? spec.Get("on_move") : DynValue.Nil;
            if (!onMove.IsNil() && onMove.Type != DataType.Function && onMove.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.ui.window: on_move must be a function");
            bool hasDragAsked = false;
            float dragAskedX = 0f, dragAskedY = 0f;
            if (draggable)
            {
                var dx = spec.Get("drag_x");
                var dy = spec.Get("drag_y");
                if (dx.Type == DataType.Number && dy.Type == DataType.Number)
                {
                    hasDragAsked = true;
                    dragAskedX = (float)Clamp(dx.Number, -4000, 4000);
                    dragAskedY = (float)Clamp(dy.Number, -4000, 4000);
                }
            }
            var onKey = spec.Get("on_key");
            if (!onKey.IsNil() && onKey.Type != DataType.Function && onKey.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.ui.window: on_key must be a function");
            // Lane B399: on_fold is mod API 27 (25 is blitz-scorers-cheat's, 26 is save-editor-1's).
            var onFold = m.Manifest.Api >= 27 ? spec.Get("on_fold") : DynValue.Nil;
            if (!onFold.IsNil() && onFold.Type != DataType.Function && onFold.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.ui.window: on_fold must be a function");
            // Lane B422 (API 35): the window's [×] with on_close, and its place remembered across closes (remember).
            bool closable = m.Manifest.Api >= 35 && !bare && title.Length > 0 && Asked(spec, "closable", tool);
            // (API 66: a window that only folds or is resized may remember that)
            bool remember = m.Manifest.Api >= 35 && (draggable || m.Manifest.Api >= UiApi) && Asked(spec, "remember", tool);
            var onClose = m.Manifest.Api >= 35 ? spec.Get("on_close") : DynValue.Nil;
            if (!onClose.IsNil() && onClose.Type != DataType.Function && onClose.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.ui.window: on_close must be a function");
            // Review B473 (API 41): the [×] turns one of the mod's own bool settings off (close_setting). Additive like the
            // fields above: a mod on an older API that passes it gets the window it always had. The key's shape is checked
            // here; which setting it names is looked up when the player clicks (a mod may open a window before it has
            // declared its settings).
            var closeSettingValue = m.Manifest.Api >= 41 ? spec.Get("close_setting") : DynValue.Nil;
            string closeSetting = null;
            if (!closeSettingValue.IsNil())
            {
                if (closeSettingValue.Type != DataType.String || !IsSafeSettingKey(closeSettingValue.String))
                    throw new ScriptRuntimeException("ffxu.ui.window: close_setting must be the key of one of the mod's bool settings (ffxu.ui.settings)");
                if (!closable)
                    throw new ScriptRuntimeException("ffxu.ui.window: close_setting needs a [×]: a title and closable = true, on a window that is not bare");
                closeSetting = closeSettingValue.String;
            }
            // Lane B506 (API 50): a grip at the lower right corner resizes the window by drag; the size is remembered
            // with the place. min_width/min_height/max_width gate the grip, max_height (API 28) stays the height's cap.
            float minWidth = 0f, minHeight = 0f, maxWidth = 0f;
            bool resizable = false;
            if (m.Manifest.Api >= 50 && spec.Get("resizable").CastToBool())
            {
                if (bare || follow >= 0 || title.Length == 0)
                    throw new ScriptRuntimeException("ffxu.ui.window: resizable needs a title, a window that is not bare and one that does not follow a battler");
                minWidth = (float)Clamp(Number(spec, "min_width", 96), 16, 1600);
                minHeight = (float)Clamp(Number(spec, "min_height", 64), 16, 1200);
                maxWidth = (float)Clamp(Number(spec, "max_width", 1600), 0, 1600);
                if (minWidth > maxWidth)
                    throw new ScriptRuntimeException("ffxu.ui.window: min_width must not be over max_width");
                if (maxHeight > 0f && minHeight > maxHeight) // max_height 0 (API 28) is "no cap", not a height of 0
                    throw new ScriptRuntimeException("ffxu.ui.window: min_height must not be over max_height");
                resizable = true;
            }
            // The mod's ask of the current size (like drag_x/drag_y): passed only when the mod wants one.
            bool hasSizeAsked = false;
            float sizeAskedW = 0f, sizeAskedH = 0f;
            if (resizable)
            {
                var sw = spec.Get("size_w");
                var sh = spec.Get("size_h");
                if (sw.Type == DataType.Number && sh.Type == DataType.Number)
                {
                    hasSizeAsked = true;
                    sizeAskedW = (float)Clamp(sw.Number, 0, 1600);
                    sizeAskedH = (float)Clamp(sh.Number, 0, 1200);
                }
            }
            if (w.Anchor != anchor || w.Full != (area == "full") || w.X != x || w.Y != y || w.Width != width || w.Height != height
                || w.Show != show || w.Follow != follow || w.AvoidHud != avoidHud || w.Bare != bare || w.Style != style
                || w.Title != title || w.Collapsible != collapsible || w.Draggable != draggable || w.MaxHeight != maxHeight
                || w.Closable != closable || w.Resizable != resizable
                || (resizable && (w.MinWidth != minWidth || w.MinHeight != minHeight || w.MaxWidth != maxWidth)))
            {
                bool bareChanged = w.Bare != bare || w.Style != style;
                w.Anchor = anchor; w.Full = area == "full"; w.X = x; w.Y = y; w.Width = width; w.Height = height;
                w.Show = show; w.Follow = follow; w.AvoidHud = avoidHud; w.Bare = bare; w.Style = style; w.Title = title;
                w.Collapsible = collapsible; w.Draggable = draggable; w.MaxHeight = maxHeight; w.Closable = closable;
                w.Resizable = resizable;
                if (resizable) { w.MinWidth = minWidth; w.MinHeight = minHeight; w.MaxWidth = maxWidth; }
                w.LayoutDirty = true;
                if (bareChanged)
                {
                    for (int i = 0; i < w.Count; i++)
                        if (w.Items[i].Kind == ModItemKind.Image || w.Items[i].Kind == ModItemKind.Row) { w.Items[i].Dirty = true; w.Dirty = true; }
                }
            }
            w.OnKey = onKey.IsNil() ? null : onKey;
            w.OnFold = onFold.IsNil() || !collapsible ? null : onFold;
            w.OnMove = onMove.IsNil() ? null : onMove;
            w.OnClose = onClose.IsNil() ? null : onClose;
            w.CloseSetting = closeSetting;
            if (!remember && w.Remember) ForgetPlace(m.Id, w.Id);
            w.Remember = remember;
            if (!draggable)
            {
                if (w.HasDragPos) { w.HasDragPos = false; w.LayoutDirty = true; }
                w.HasDragPosAsked = false;
            }
            else if (added && remember && !hasDragAsked && RememberedPlace(m.Id, w.Id, out float rx, out float ry))
            {
                // Lane B422: opened again where the player left it; from there only a drag, or an ask of the mod's that
                // changed, moves it (the branch below: the mod asked no place this time, as before the first drag)
                w.HasDragPos = true;
                w.DragX = rx;
                w.DragY = ry;
                w.LayoutDirty = true;
            }
            else if (hasDragAsked != w.HasDragPosAsked || (hasDragAsked && (Math.Abs(dragAskedX - w.DragPosAskedX) > 0.5f || Math.Abs(dragAskedY - w.DragPosAskedY) > 0.5f)))
            {
                w.HasDragPosAsked = hasDragAsked;
                w.DragPosAskedX = dragAskedX;
                w.DragPosAskedY = dragAskedY;
                w.HasDragPos = hasDragAsked;
                w.DragX = dragAskedX;
                w.DragY = dragAskedY;
                w.LayoutDirty = true;
            }
            // Lane B506 (API 50): the size, the same rules as the place: reopened where the player left it; a changed
            // ask of the mod's wins over it.
            if (!resizable)
            {
                if (w.HasSize) { w.HasSize = false; w.LayoutDirty = true; }
                w.HasSizeAsked = false;
            }
            else if (added && remember && !hasSizeAsked && RememberedSize(m.Id, w.Id, out float rw, out float rh))
            {
                w.HasSize = true;
                w.SizeW = rw;
                w.SizeH = rh;
                w.LayoutDirty = true;
            }
            else if (hasSizeAsked != w.HasSizeAsked || (hasSizeAsked && (Math.Abs(sizeAskedW - w.SizeAskedW) > 0.5f || Math.Abs(sizeAskedH - w.SizeAskedH) > 0.5f)))
            {
                w.HasSizeAsked = hasSizeAsked;
                w.SizeAskedW = sizeAskedW;
                w.SizeAskedH = sizeAskedH;
                w.HasSize = hasSizeAsked;
                w.SizeW = sizeAskedW;
                w.SizeH = sizeAskedH;
                w.LayoutDirty = true;
            }
            // Lane B538: a window that remembers comes back folded as the player left it (like its place and its size).
            // The remembered fold keeps the ask it was made against: the same ask holds it (below, nothing changes); an
            // ask of the mod's that changed wins, as it does for a place.
            if (!collapsible)
            {
                if (w.Collapsed) { w.Collapsed = false; w.LayoutDirty = true; }
                if (w.CollapsedSeen)
                {
                    // it was collapsible until now, so it unfolds here: a fold of its own no longer exists to come back
                    if (w.Remember) ForgetFold(m.Id, w.Id);
                    w.CollapsedSeen = false;
                }
            }
            else if (added && remember && RememberedFold(m.Id, w.Id, out bool keptAsk, out bool keptFolded))
            {
                w.CollapsedSeen = true;
                w.CollapsedAsked = keptAsk;
                w.Collapsed = keptFolded;
                w.LayoutDirty = true;
            }
            if (collapsible && (!w.CollapsedSeen || collapsed != w.CollapsedAsked))
            {
                w.CollapsedSeen = true;
                w.CollapsedAsked = collapsed;
                if (w.Collapsed != collapsed) { w.Collapsed = collapsed; w.LayoutDirty = true; }
                if (remember) RememberFold(m.Id, w.Id, collapsed, collapsed); // the mod's own ask is what a reopen compares with
            }
        }

        private static bool Asked(Table spec, string name, bool none) { var v = spec.Get(name); return v.IsNil() ? none : v.CastToBool(); }

        private void ReadWindow(Mod m, ModWindow w, Table spec, bool added)
        {
            ReadFrame(m, w, spec, added);
            bool bare = w.Bare;
            var items = spec.Get("items");
            if (!items.IsNil() && items.Type != DataType.Table) throw new ScriptRuntimeException("ffxu.ui.window: items must be a table");
            int n = items.IsNil() ? 0 : items.Table.Length;
            if (n > MaxItems) throw new ScriptRuntimeException($"ffxu.ui.window: a window has {MaxItems} items at most");
            bool interactive = false;
            UnseeInputs(w); // lane B597 (API 58)
            for (int i = 0; i < n; i++)
            {
                var it = items.Table.Get(i + 1);
                if (it.Type != DataType.Table) throw new ScriptRuntimeException($"ffxu.ui.window: item {i + 1} must be a table like {{\"text\", \"Hello\"}}");
                while (w.Items.Count <= i) w.Items.Add(new ModItem());
                var item = w.Items[i];
                if (i >= w.Count) { item.Reset(ModItemKind.Text); w.LayoutDirty = true; }
                ReadItem(m, w, item, it.Table, i + 1);
                interactive |= item.Kind == ModItemKind.Button || item.Kind == ModItemKind.List
                    || item.Kind == ModItemKind.Tabs || item.Kind == ModItemKind.Section || item.Kind == ModItemKind.Cards
                    || item.Kind == ModItemKind.Table || item.Kind == ModItemKind.Flow || item.Kind == ModItemKind.TextInput;
            }
            DropInputs(w); // lane B597 (API 58): the fields whose items are gone
            if (n != w.Count) { w.Count = n; w.LayoutDirty = true; }
            // review B270: a bare window has no box, so one that took clicks or keys would be an unseen trap over the game
            if (bare && (interactive || w.OnKey != null))
            {
                w.OnKey = null;
                if (w.Interactive) { w.Interactive = false; w.LayoutDirty = true; }
                throw new ScriptRuntimeException("ffxu.ui.window: a bare window takes no buttons, lists or on_key");
            }
            if (interactive || w.OnKey != null) { if (!w.Interactive) { w.Interactive = true; w.LayoutDirty = true; } }
            else if (w.Interactive) { w.Interactive = false; w.LayoutDirty = true; }
        }

        private void ReadItem(Mod m, ModWindow w, ModItem item, Table t, int index)
        {
            m.Budget.Charge(8);
            var where = new Where(index);
            var kindValue = t.Get(1);
            if (kindValue.Type != DataType.String) throw new ScriptRuntimeException($"{where.Format()}: the first value must be its kind ({string.Join(", ", KindNames)})");
            int k = Array.IndexOf(KindNames, kindValue.String);
            if (k < 0) throw new ScriptRuntimeException($"{where.Format()}: no kind '{kindValue.String}' ({string.Join(", ", KindNames)})");
            var kind = (ModItemKind)k;
            if (kind == ModItemKind.Table && m.Manifest.Api < 35)
                throw new ScriptRuntimeException($"{where.Format()}: '{kindValue.String}' is mod API 35 (mod.toml says api = {m.Manifest.Api})");
            if (kind == ModItemKind.Flow && m.Manifest.Api < 48)
                throw new ScriptRuntimeException($"{where.Format()}: '{kindValue.String}' is mod API 48 (mod.toml says api = {m.Manifest.Api})");
            if (kind == ModItemKind.TextInput && m.Manifest.Api < 58)
                throw new ScriptRuntimeException($"{where.Format()}: '{kindValue.String}' is mod API 58 (mod.toml says api = {m.Manifest.Api})");
            if (kind >= ModItemKind.Tabs && m.Manifest.Api < 28)
                throw new ScriptRuntimeException($"{where.Format()}: '{kindValue.String}' is mod API 28 (mod.toml says api = {m.Manifest.Api})");
            // read what may be refused before the item changes: half a text_input must never be drawn (lane B597)
            string id = Text(t, "id", "");
            uint color = Color(t, "color", where);
            int size = (int)Clamp(Number(t, kind == ModItemKind.Image || kind == ModItemKind.Bar ? "height" : "size", 0), 0, 512);
            int width = (int)Clamp(Number(t, "width", 0), 0, 1024);
            bool bold = t.Get("bold").CastToBool();
            bool highlight = m.Manifest.Api >= 21 && t.Get("highlight").CastToBool();
            int align = Choice(t, "align", AlignNames, 0, where);
            var typed = kind == ModItemKind.TextInput ? ReadTextInput(m, w, id, t, where) : default;
            if (kind != item.Kind) { item.Reset(kind); w.LayoutDirty = true; }
            item.Id = id;
            bool changed = false;
            string text = "", value = "", image = "";
            double number = 0;
            DynValue handler = null;
            switch (kind)
            {
                case ModItemKind.Text: text = Clip(Positional(t, 2), ItemTextLength); break;
                case ModItemKind.Row: text = Clip(Positional(t, 2), ItemTextLength); value = Clip(Positional(t, 3), ItemTextLength); break;
                case ModItemKind.Bar:
                    number = Clamp(Number(t, 2, 0), 0, 1);
                    text = Clip(Text(t, "label", ""), ItemTextLength); value = Clip(Text(t, "value", ""), ItemTextLength);
                    break;
                case ModItemKind.Image:
                    image = Positional(t, 2);
                    if (image != item.Text) item.ImagePath = ImagePath(m, image, where);
                    text = image;
                    break;
                case ModItemKind.Button:
                    text = Clip(Positional(t, 2), ItemTextLength);
                    handler = Function(t, "on_click", where);
                    break;
                case ModItemKind.List:
                    handler = Function(t, "on_select", where);
                    changed |= Rows(m, item, t.Get(2), where);
                    int selected = (int)Clamp(Number(t, "selected", 0), 0, MaxListRows);
                    if (selected != item.Selected) { item.Selected = selected; changed = true; }
                    break;
                case ModItemKind.Space: number = Clamp(Number(t, 2, 8), 0, 400); break;
                case ModItemKind.Tabs:
                    handler = Function(t, "on_click", where);
                    changed |= ReadTabsItem(m, item, t, where);
                    break;
                case ModItemKind.Section:
                {
                    text = Clip(Positional(t, 2), ItemTextLength);
                    handler = Function(t, "on_toggle", where);
                    bool secCollapsed = t.Get("collapsed").CastToBool();
                    bool secDisabled = t.Get("disabled").CastToBool();
                    string secHint = Clip(Text(t, "hint", ""), ItemTextLength);
                    if (item.Collapsed != secCollapsed || item.Disabled != secDisabled || item.Hint != secHint)
                    {
                        item.Collapsed = secCollapsed; item.Disabled = secDisabled; item.Hint = secHint;
                        changed = true;
                    }
                    break;
                }
                case ModItemKind.Cards:
                    handler = Function(t, "on_select", where);
                    changed |= ReadCardsItem(m, item, t, where);
                    break;
                case ModItemKind.Table:
                    changed |= ReadTableItem(m, item, t, where);
                    break;
                case ModItemKind.Flow:
                    changed |= ReadFlowItem(m, item, t, where);
                    handler = item.Handler;
                    break;
                case ModItemKind.TextInput: changed |= TakeTextInput(m, w, item, typed); break;
            }
            if (item.Text != text || item.Value != value || item.Number != number || item.Color != color || item.Size != size
                || item.Width != width || item.Bold != bold || item.Highlight != highlight || item.Align != align)
            {
                item.Text = text; item.Value = value; item.Number = number; item.Color = color; item.Size = size;
                item.Width = width; item.Bold = bold; item.Highlight = highlight; item.Align = align;
                changed = true;
            }
            item.Handler = handler;
            if (changed) { item.Dirty = true; w.Dirty = true; }
        }

        private static bool Rows(Mod m, ModItem item, DynValue rows, Where where)
        {
            if (rows.Type != DataType.Table) throw new ScriptRuntimeException($"{where.Format()}: a list's second value must be a table of rows");
            int n = Math.Min(rows.Table.Length, MaxListRows);
            m.Budget.Charge(n * 4L);
            bool changed = n != item.Rows.Count | LeftOut(ref item.Cut, rows.Table.Length - n);
            for (int i = 0; i < n; i++)
            {
                string row = Clip(rows.Table.Get(i + 1).ToPrintString(), ItemTextLength);
                if (i < item.Rows.Count) { if (item.Rows[i] != row) { item.Rows[i] = row; changed = true; } }
                else item.Rows.Add(row);
            }
            if (item.Rows.Count > n) item.Rows.RemoveRange(n, item.Rows.Count - n);
            return changed;
        }

        /// <summary>Lane B610: notes how many entries a cap left out (<see cref="ModItem.Cut"/>); true when that changed.</summary>
        private static bool LeftOut(ref int field, int count)
        {
            if (count < 0) count = 0;
            if (field == count) return false;
            field = count;
            return true;
        }

        /// <summary>The image's full path, inside the mod's folder and a valid .png of at most 1 MiB and 1024×1024 px; else an error.</summary>
        private static string ImagePath(Mod m, string file, Where where)
        {
            string refused = ImageRefused(m, file, out string path);
            return refused == null ? path : throw new ScriptRuntimeException($"{where.Format()}: {refused}");
        }

        /// <summary>Why the host cannot draw this picture; null when it can (then <paramref name="path"/> is the file; "" for no picture).</summary>
        private static string ImageRefused(Mod m, string file, out string path)
        {
            path = "";
            if (file.Length == 0) return null;
            m.Budget.Charge(1024);
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || file.Length > 200 || file.IndexOf('\0') >= 0
                || Path.IsPathRooted(file) || file.Contains(":") || file.StartsWith("/", StringComparison.Ordinal) || file.StartsWith("\\", StringComparison.Ordinal))
                return $"'{file}' is not a .png file inside the mod's folder";
            foreach (var part in file.Split('/', '\\'))
                if (part.Length == 0 || part == "." || part == "..") return $"'{file}' is not a .png file inside the mod's folder";
            string full = Path.Combine(m.Folder, file.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return $"{file} is missing";
            if (!IsInsideFolder(m.Folder, full)) return $"{file} points outside the mod's folder";
            try
            {
                if (new FileInfo(full).Length > ImageBytes) return $"{file} is over 1 MiB";
                var header = new byte[24];
                int read = 0;
                using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    while (read < header.Length)
                    {
                        int got = fs.Read(header, read, header.Length - read);
                        if (got <= 0) break;
                        read += got;
                    }
                if (!CheckPngHeader(header, read, out string pngError))
                    return $"{file} {pngError}";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return $"{file}: {e.Message}";
            }
            path = full;
            return null;
        }

        /// <summary>Validates a PNG's 8-byte signature and IHDR dimensions (1..1024 px) before decoding, stopping
        /// renamed non-PNGs and decompression bombs before ImageConversion.LoadImage allocates pixels.</summary>
        public static bool CheckPngHeader(byte[] bytes, int count, out string error)
        {
            error = null;
            if (bytes == null || count < 24) { error = "is not a valid PNG"; return false; }
            for (int i = 0; i < PngSignature.Length; i++)
                if (bytes[i] != PngSignature[i]) { error = "is not a valid PNG"; return false; }
            uint ihdrLen = (uint)bytes[8] << 24 | (uint)bytes[9] << 16 | (uint)bytes[10] << 8 | bytes[11];
            if (ihdrLen != 13 || bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R')
            { error = "is not a valid PNG"; return false; }
            uint width = (uint)bytes[16] << 24 | (uint)bytes[17] << 16 | (uint)bytes[18] << 8 | bytes[19];
            uint height = (uint)bytes[20] << 24 | (uint)bytes[21] << 16 | (uint)bytes[22] << 8 | bytes[23];
            if (width == 0 || height == 0) { error = "is not a valid PNG"; return false; }
            if (width > MaxImagePixels || height > MaxImagePixels)
            { error = $"is over {MaxImagePixels} px ({width}x{height})"; return false; }
            return true;
        }

        private DynValue SetItem(Mod m, CallbackArguments a)
        {
            if (m.Manifest.Api >= UiApi) return Set66(m, a);
            UiCall(m, "set");
            string windowId = a.AsType(0, "set", DataType.String).String;
            string itemId = a.AsType(1, "set", DataType.String).String;
            return SetItemValue(m, windowId, itemId, a[2]) ? DynValue.True : DynValue.False;
        }

        /// <summary>Updates one element by id without allocating on unchanged values (also called directly by allocation tests).
        /// False when there is no such element, or when the value is none the element can show (lane B610: tabs and cards
        /// answered true to anything and changed nothing; a word for a list, a table or a chart stopped the mod).</summary>
        public bool SetItemValue(Mod m, string windowId, string itemId, DynValue value)
        {
            if (m.Manifest.Api >= UiApi)
            {
                _set66.Clear();
                return Apply66(m, windowId, Plan66(m, windowId, itemId, value)) == null;
            }
            var w = Find(m, windowId);
            if (w == null) return false;
            for (int i = 0; i < w.Count; i++)
            {
                var item = w.Items[i];
                if (item.Id != itemId) continue;
                var where = new Where(windowId, itemId);
                bool changed = false;
                switch (item.Kind)
                {
                    case ModItemKind.Row: changed = Assign(ref item.Value, Clip(value.ToPrintString(), ItemTextLength)); break;
                    case ModItemKind.Bar:
                        if (value.Type == DataType.Number) { double f = Clamp(value.Number, 0, 1); changed = item.Number != f; item.Number = f; }
                        else if (value.Type == DataType.Table)
                        {
                            double f = Clamp(Number(value.Table, "fill", item.Number), 0, 1);
                            changed = item.Number != f; item.Number = f;
                            var vVal = value.Table.Get("value");
                            if (!vVal.IsNil()) changed |= Assign(ref item.Value, Clip(vVal.ToPrintString(), ItemTextLength));
                            var vLab = value.Table.Get("label");
                            if (!vLab.IsNil()) changed |= Assign(ref item.Text, Clip(vLab.ToPrintString(), ItemTextLength));
                        }
                        else throw new ScriptRuntimeException($"{where.Format()}: a bar takes a number (0..1) or {{fill=, value=, label=}}");
                        break;
                    case ModItemKind.List:
                        if (value.Type == DataType.Number)
                        {
                            int sel = (int)Clamp(value.Number, 0, MaxListRows);
                            changed = sel != item.Selected; item.Selected = sel;
                        }
                        else if (value.Type != DataType.Table) return false;
                        else changed = Rows(m, item, value, where);
                        break;
                    case ModItemKind.Image:
                    {
                        string file = value.ToPrintString();
                        if (file != item.Text) { item.ImagePath = ImagePath(m, file, where); item.Text = file; changed = true; }
                        break;
                    }
                    case ModItemKind.Table:
                        if (value.Type != DataType.Table) return false;
                        changed = ReadTableRows(m, item, value, where, item.Columns.Count);
                        break;
                    case ModItemKind.Flow:
                    {
                        // API 48 (lane B464): a fresh { width, height, nodes, edges, path } graph, as for the window item
                        // (the holder is the script's own: a table of no script refuses a script's table, so every call threw)
                        if (value.Type != DataType.Table) return false;
                        var holder = new Table(m.Script);
                        holder.Set(2, value);
                        changed = ReadFlowItem(m, item, holder, where, set: true);
                        break;
                    }
                    case ModItemKind.Tabs:
                        if (value.Type != DataType.Table) return false;
                        changed = ReadTabs(m, item, value, where);
                        break;
                    case ModItemKind.Cards:
                        if (value.Type == DataType.Number)
                        {
                            int card = (int)Clamp(value.Number, 0, MaxCards);
                            changed = card != item.Selected; item.Selected = card;
                        }
                        else if (value.Type != DataType.Table) return false;
                        else changed = ReadCards(m, item, value, where); // its max_height and its selected card stay
                        break;
                    case ModItemKind.TextInput: changed = item.Input != null && SetInputText(m, item.Input, value.ToPrintString()); break;
                    case ModItemKind.Space: { double h = Clamp(value.CastToNumber() ?? 0, 0, 400); changed = item.Number != h; item.Number = h; break; }
                    default: changed = Assign(ref item.Text, Clip(value.ToPrintString(), ItemTextLength)); break;
                }
                if (changed) { item.Dirty = true; w.Dirty = true; }
                return true;
            }
            return false;
        }

        private static bool Assign(ref string field, string value)
        {
            if (field == value) return false;
            field = value;
            return true;
        }

        // ---- input from the view ---------------------------------------------------------------------------------------

        /// <summary>The player clicked item <paramref name="index"/> (0-based) of a window; a list's
        /// <paramref name="row"/> is 1-based. Runs its on_click or on_select under the event budget.</summary>
        public void Click(ModWindow w, int index, int row = 0)
        {
            if (w.Modern) { Press66(w, index, row); return; }
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count) return;
            var item = w.Items[index];
            if (item.Kind == ModItemKind.List)
            {
                if (row < 1 || row > item.Rows.Count) return;
                if (item.Selected != row) { item.Selected = row; item.Dirty = true; w.Dirty = true; }
            }
            if (item.Handler == null) return;
            PlayerActs(m);
            PushState(m);
            if (item.Kind == ModItemKind.List) { m.Args1[0] = DynValue.NewNumber(row); InvokeByPlayer(m, item.Handler, m.Args1, "on_select"); }
            else InvokeByPlayer(m, item.Handler, m.Args0, "on_click");
        }

        /// <summary>A key went down while the pointer was over window <paramref name="w"/> (which has on_key).</summary>
        public void WindowKey(ModWindow w, string key)
        {
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || !w.WantsKeys) return;
            // API 66: a key the window names has its own handler; the others are on_key's
            var fn = w.NamedKeys.Count > 0 && w.NamedKeys.TryGetValue(FFXU.Runtime.ModKeys.Parse(key), out var own) ? own : w.OnKey;
            if (fn == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args1[0] = DynValue.NewString(key ?? "");
            InvokeByPlayer(m, fn, m.Args1, "on_key");
        }

        /// <summary>A bound key (<c>ffxu.keys.bind</c>) went down: the <c>key</c> event, to its mod only.</summary>
        public void BoundKey(string modId, string name)
        {
            var m = Find(modId);
            if (m == null || !m.Running) return;
            PlayerActs(m);
            FireTo(m, (int)ModEvent.Key, DynValue.NewString(name ?? ""), DynValue.Nil, DynValue.Nil, 1);
        }

        private void FireTo(Mod m, int index, DynValue a, DynValue b, DynValue c, int count)
        {
            var list = m.Handlers[index];
            if (!m.Running || list == null || list.Count == 0) return;
            PushState(m);
            var args = count == 0 ? m.Args0 : count == 1 ? m.Args1 : count == 2 ? m.Args2 : m.Args3;
            if (count > 0) args[0] = a;
            if (count > 1) args[1] = b;
            if (count > 2) args[2] = c;
            int n = list.Count;
            bool emptied = false; // a slot ffxu.off emptied before this dispatch (from any event's handler)
            for (int h = 0; h < n && m.Running; h++)
                if (list[h] is { } fn) InvokeByPlayer(m, fn, args, EventNames[index]); // (only a bound key comes here)
                else emptied = true;
            DropEmptied(m, list, emptied);
        }

        // ---- ffxu.keys.bind -----------------------------------------------------------------------------------------

        private DynValue BindKey(Mod m, CallbackArguments a)
        {
            string name = a.AsType(0, "bind", DataType.String).String;
            string key = a.AsType(1, "bind", DataType.String).String;
            var labelValue = a.AsType(2, "bind", DataType.String, true);
            string label = labelValue.IsNil() ? name : Clip(labelValue.String, 48);
            if (!ModManifest.ValidId(name)) throw new ScriptRuntimeException($"ffxu.keys.bind: '{name}' must be lowercase letters, digits, - or _");
            // the player's own key for it: [keys] in the mod's settings.toml
            if (m.Settings != null && m.Settings.TryGetValue("keys", out var keys) && keys is Dictionary<string, object> chosen
                && chosen.TryGetValue(name, out var mine) && mine is string mineKey && mineKey.Length > 0)
                key = mineKey;
            if (!m.Keys.Contains(name) && m.Keys.Count >= MaxKeys) throw new ScriptRuntimeException($"ffxu.keys.bind: a mod binds {MaxKeys} keys at most");
            string refused = _services.BindKey(m.Id, m.Name, name, key, label);
            if (refused != null) return DynValue.NewTuple(DynValue.False, DynValue.NewString(refused));
            if (!m.Keys.Contains(name)) m.Keys.Add(name);
            // B464 review: and the key that was bound, by its Input System name (the name a window's on_key gets).
            // The player's own key from settings.toml replaces the one asked for, so a mod with more than one
            // choice for a key (the first is FFXU's) cannot know what it has unless the host says.
            var bound = FFXU.Runtime.ModKeys.Parse(key);
            return DynValue.NewTuple(DynValue.True,
                DynValue.NewString(bound == UnityEngine.InputSystem.Key.None ? key : bound.ToString()));
        }

        // ---- ffxu.state, API 2 ----------------------------------------------------------------------------------------

        private void PushState2(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.Entrance != s.Entrance) { p.Entrance = s.Entrance; m.State.Set("entrance", DynValue.NewNumber(s.Entrance)); }
            if (all || !string.Equals(p.RoomCode, s.RoomCode, StringComparison.Ordinal)) { p.RoomCode = s.RoomCode; m.State.Set("room_code", DynValue.NewString(s.RoomCode ?? "")); }
            if (all || p.Story != s.Story) { p.Story = s.Story; m.State.Set("story", DynValue.NewNumber(s.Story)); }
            if (all || p.Gil != s.Gil) { p.Gil = s.Gil; m.State.Set("gil", DynValue.NewNumber(s.Gil)); }
            if (all || p.PlayTime != s.PlayTime) { p.PlayTime = s.PlayTime; m.State.Set("play_time", DynValue.NewNumber(s.PlayTime)); }
            if (all || p.Classic != s.Classic) { p.Classic = s.Classic; m.State.Set("look", DynValue.NewString(s.Classic ? "classic" : "remastered")); }
            if (all || p.Turn != s.Turn) { p.Turn = s.Turn; m.State.Set("turn", s.Turn < 0 ? DynValue.Nil : DynValue.NewNumber(s.Turn)); }
        }

        /// <summary>The battlers' tables, rebuilt only where a battler changed (every mod).</summary>
        private void PushBattlers(Mod m, bool all)
        {
            var s = _state;
            var was = m.PushedBattlers;
            bool battleInfo = m.Manifest.Api >= BattleInfoApi;
            int api = m.Manifest.Api;
            bool enemies = false;
            for (int i = 0; i < s.Battlers.Count; i++)
            {
                var now = s.Battlers[i];
                if (i >= was.Count)
                {
                    var data = new Table(m.Script);
                    m.BattlerTables.Add(data);
                    Table statuses = null;
                    if (battleInfo)
                    {
                        statuses = new Table(m.Script);
                        data.Set("statuses", ReadOnly(m, statuses, "ffxu.state.battlers[" + (i + 1) + "].statuses"));
                    }
                    m.BattlerStatusTables.Add(statuses);
                    Table counters = null;
                    if (api >= 20)
                    {
                        counters = new Table(m.Script);
                        data.Set("status_counters", ReadOnly(m, counters, "ffxu.state.battlers[" + (i + 1) + "].status_counters"));
                    }
                    m.BattlerCounterTables.Add(counters);
                    was.Add(now);
                    m.Battlers.Set(i + 1, ReadOnly(m, data, "ffxu.state.battlers[" + (i + 1) + "]"));
                    Battler(data, counters, now, default, true, battleInfo, api);
                    if (statuses != null) PushBattlerStatuses(statuses, now);
                    enemies = true;
                }
                else if (all || !now.Same(was[i]))
                {
                    var prev = was[i];
                    if (now.Index != prev.Index || now.Enemy != prev.Enemy) enemies = true;
                    was[i] = now;
                    Table counters = i < m.BattlerCounterTables.Count ? m.BattlerCounterTables[i] : null;
                    Battler(m.BattlerTables[i], counters, now, prev, all, battleInfo, api);
                    if (battleInfo && m.BattlerStatusTables[i] is { } st
                        && (all || EffectiveStatusMask(now) != EffectiveStatusMask(prev)))
                        PushBattlerStatuses(st, now);
                }
            }
            while (was.Count > s.Battlers.Count)
            {
                int last = was.Count - 1;
                m.Battlers.Remove(last + 1);
                m.BattlerTables.RemoveAt(last);
                m.BattlerStatusTables.RemoveAt(last);
                if (last < m.BattlerCounterTables.Count) m.BattlerCounterTables.RemoveAt(last);
                was.RemoveAt(last);
                enemies = true;
            }
            if (m.Enemies != null && (enemies || all))
            {
                m.Enemies.Clear();
                int n = 0;
                for (int i = 0; i < was.Count; i++)
                    if (was[i].Enemy) m.Enemies.Set(++n, m.Battlers.Get(i + 1));
            }
        }

        private static ulong EffectiveStatusMask(in ModBattler b)
        {
            ulong mask = b.StatusMask & BattleStatuses.DisplayMask;
            if (!b.HasStatusMask && mask == 0)
            {
                if (b.Haste) mask |= 1UL << BattleStatuses.BitHaste;
                if (b.Slow) mask |= 1UL << BattleStatuses.BitSlow;
            }
            return mask;
        }

        private static void PushBattlerStatuses(Table statuses, in ModBattler b)
        {
            ulong mask = EffectiveStatusMask(b);
            var all = BattleStatuses.All;
            int n = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if ((mask & all[i].Mask) == 0) continue;
                statuses.Set(++n, StatusDynValues[i]);
            }
            for (int k = statuses.Length; k > n; k--) statuses.Remove(k);
        }

        private static void Battler(Table t, Table counters, in ModBattler b, in ModBattler was, bool all, bool battleInfo, int api)
        {
            bool hidden = b.Enemy && !b.Revealed, wasHidden = was.Enemy && !was.Revealed;
            if (all || b.Index != was.Index) t.Set("index", DynValue.NewNumber(b.Index));
            if (all || !string.Equals(b.Name, was.Name, StringComparison.Ordinal)) t.Set("name", DynValue.NewString(b.Name ?? ""));
            if (all || !string.Equals(b.Letter, was.Letter, StringComparison.Ordinal)) t.Set("letter", DynValue.NewString(b.Letter ?? ""));
            if (all || b.Targetable != was.Targetable) t.Set("targetable", b.Targetable ? DynValue.True : DynValue.False);
            if (all || b.Enemy != was.Enemy) t.Set("enemy", b.Enemy ? DynValue.True : DynValue.False);
            if (all || hidden != wasHidden) t.Set("revealed", !hidden ? DynValue.True : DynValue.False);
            if (all || hidden != wasHidden || (!hidden && b.Hp != was.Hp))
                t.Set("hp", hidden ? DynValue.Nil : DynValue.NewNumber(b.Hp));
            if (all || hidden != wasHidden || (!hidden && b.MaxHp != was.MaxHp))
                t.Set("max_hp", hidden ? DynValue.Nil : DynValue.NewNumber(b.MaxHp));
            if (all || hidden != wasHidden || (!hidden && b.Mp != was.Mp))
                t.Set("mp", hidden ? DynValue.Nil : DynValue.NewNumber(b.Mp));
            if (all || hidden != wasHidden || (!hidden && b.MaxMp != was.MaxMp))
                t.Set("max_mp", hidden ? DynValue.Nil : DynValue.NewNumber(b.MaxMp));
            if (all || b.Ctb != was.Ctb) t.Set("ctb", DynValue.NewNumber(b.Ctb));
            if (all || b.Dead != was.Dead) t.Set("dead", b.Dead ? DynValue.True : DynValue.False);
            if (all || b.Haste != was.Haste) t.Set("haste", b.Haste ? DynValue.True : DynValue.False);
            if (all || b.Slow != was.Slow) t.Set("slow", b.Slow ? DynValue.True : DynValue.False);
            if (all || b.Acting != was.Acting) t.Set("acting", b.Acting ? DynValue.True : DynValue.False);
            double rx = b.OnScreen ? Math.Round(b.X, 4) : 0, wrx = was.OnScreen ? Math.Round(was.X, 4) : 0;
            if (all || b.OnScreen != was.OnScreen || (b.OnScreen && rx != wrx))
                t.Set("x", b.OnScreen ? DynValue.NewNumber(rx) : DynValue.Nil);
            double ry = b.OnScreen ? Math.Round(b.Y, 4) : 0, wry = was.OnScreen ? Math.Round(was.Y, 4) : 0;
            if (all || b.OnScreen != was.OnScreen || (b.OnScreen && ry != wry))
                t.Set("y", b.OnScreen ? DynValue.NewNumber(ry) : DynValue.Nil);
            if (api >= 10)
            {
                bool hasRage = b.Enemy && b.RonsoRage > 0, hadRage = was.Enemy && was.RonsoRage > 0;
                if (all || hasRage != hadRage || (hasRage && b.RonsoRage != was.RonsoRage))
                    t.Set("ronso_rage", hasRage ? DynValue.NewNumber(b.RonsoRage) : DynValue.Nil);
            }
            if (battleInfo) BattlerLimit(t, b, was, all);
            if (api >= 13) BattlerArena(t, b, was, all);
            if (api >= 14) Battler14(t, b, was, all);
            if (api >= 15) Battler15(t, b, was, all);
            if (api >= 20) Battler20(t, counters, b, was, all);
            if (api >= 31) Battler31(t, b, was, all);
        }

        /// <summary>
        /// Review B272: the Overdrive fields (API 11), written only when they change (a <c>Table.Set</c> makes a key and a
        /// value, and a battler's table is rewritten every update its head moves on the screen), so they add nothing a
        /// frame. A party member's gauge always shows; an enemy's only while the game draws its bar.
        /// </summary>
        private static void BattlerLimit(Table t, in ModBattler b, in ModBattler was, bool all)
        {
            bool show = !b.Enemy || b.LimitBar, wasShown = !was.Enemy || was.LimitBar;
            if (all || b.LimitBar != was.LimitBar) t.Set("limit_bar", b.LimitBar ? DynValue.True : DynValue.False);
            if (all || show != wasShown || show && b.Limit != was.Limit)
                t.Set("limit", show ? DynValue.NewNumber(b.Limit) : DynValue.Nil);
            if (all || show != wasShown || show && b.LimitMax != was.LimitMax)
                t.Set("limit_max", show ? DynValue.NewNumber(b.LimitMax) : DynValue.Nil);
        }

        // ---- ffxu.store: kept across reloads (and, with keep_store, across restarts) ---------------------------------

        /// <summary>What a mod's store held when it last stopped (for the tests and the self-test), or null.</summary>
        public IReadOnlyDictionary<object, object> Kept(string id) => _kept.TryGetValue(id, out var k) ? k : null;

        private void KeepStore(Mod m)
        {
            int entries = 0, bytes = 0;
            string error = null;
            var tree = ToTree(m.Store, 0, ref entries, ref bytes, ref error);
            if (error != null)
            {
                _kept[m.Id] = new Dictionary<object, object>();
                _services.Log(m.Id, "ffxu.store not kept (it starts empty): " + error, true);
                return;
            }
            _kept[m.Id] = tree;
            if (!m.Manifest.KeepStore || string.IsNullOrEmpty(StoreFolder)) return;
            try
            {
                Directory.CreateDirectory(StoreFolder);
                string path = Path.Combine(StoreFolder, m.Id + StoreFileSuffix);
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, WriteJson(tree));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temporary, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _services.Log(m.Id, "ffxu.store not saved: " + e.Message, true);
            }
        }

        private Dictionary<object, object> ReadStoreFile(Mod m)
        {
            if (string.IsNullOrEmpty(StoreFolder)) return null;
            string path = Path.Combine(StoreFolder, m.Id + StoreFileSuffix);
            try
            {
                if (!File.Exists(path)) return null;
                if (new FileInfo(path).Length > StoreBytes * 6 + 4096)
                {
                    _services.Log(m.Id, "ffxu.store: " + m.Id + StoreFileSuffix + " not read (file too large)", true);
                    return null;
                }
                int at = 0;
                string text = File.ReadAllText(path);
                if (ReadJson(text, ref at, 0) is not Dictionary<object, object> root)
                    throw new FormatException("expected a JSON object");
                Skip(text, ref at);
                if (at != text.Length) throw new FormatException("unexpected trailing text");
                return root;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException)
            {
                _services.Log(m.Id, "ffxu.store: " + m.Id + StoreFileSuffix + " not read (" + e.Message + ")", true);
                return null;
            }
        }

        private static Dictionary<object, object> ToTree(Table t, int depth, ref int entries, ref int bytes, ref string error)
        {
            var d = new Dictionary<object, object>();
            if (depth >= StoreDepth) { error = $"tables nest deeper than {StoreDepth}"; return d; }
            foreach (var pair in t.Pairs)
            {
                if (error != null) return d;
                if (++entries > StoreEntries) { error = $"more than {StoreEntries} entries"; return d; }
                object key;
                if (pair.Key.Type == DataType.String) { key = pair.Key.String; bytes += pair.Key.String.Length; }
                else if (pair.Key.Type == DataType.Number && !double.IsNaN(pair.Key.Number) && !double.IsInfinity(pair.Key.Number)) { key = pair.Key.Number; bytes += 8; }
                else continue; // other keys aren't kept
                object value;
                switch (pair.Value.Type)
                {
                    case DataType.String: value = pair.Value.String; bytes += pair.Value.String.Length; break;
                    case DataType.Number: value = double.IsNaN(pair.Value.Number) || double.IsInfinity(pair.Value.Number) ? 0.0 : pair.Value.Number; bytes += 8; break;
                    case DataType.Boolean: value = pair.Value.Boolean; bytes += 1; break;
                    case DataType.Table: value = ToTree(pair.Value.Table, depth + 1, ref entries, ref bytes, ref error); break;
                    default: continue; // functions and the rest aren't kept
                }
                if (bytes > StoreBytes) { error = $"over {StoreBytes / 1024} KiB"; return d; }
                d[key] = value;
            }
            return d;
        }

        private static void FillStore(Table into, Dictionary<object, object> tree, Script script)
        {
            foreach (var kv in tree)
            {
                DynValue key = kv.Key is string s ? DynValue.NewString(s) : DynValue.NewNumber((double)kv.Key);
                into.Set(key, kv.Value switch
                {
                    string str => DynValue.NewString(str),
                    double n => DynValue.NewNumber(n),
                    bool b => DynValue.NewBoolean(b),
                    Dictionary<object, object> sub => DynValue.NewTable(Sub(sub, script)),
                    _ => DynValue.Nil,
                });
            }
        }

        private static Table Sub(Dictionary<object, object> tree, Script script)
        {
            var t = new Table(script);
            FillStore(t, tree, script);
            return t;
        }

        // The file: JSON objects whose keys say their type ("s:name", "n:1").
        public static string WriteJson(Dictionary<object, object> tree)
        {
            var b = new StringBuilder();
            Write(b, tree);
            return b.ToString();
        }

        private static void Write(StringBuilder b, object v)
        {
            switch (v)
            {
                case string s: Quote(b, s); break;
                case double n: b.Append(double.IsNaN(n) || double.IsInfinity(n) ? "0" : n.ToString("R", CultureInfo.InvariantCulture)); break;
                case bool f: b.Append(f ? "true" : "false"); break;
                case Dictionary<object, object> d:
                    b.Append('{');
                    bool first = true;
                    foreach (var kv in d)
                    {
                        if (!first) b.Append(',');
                        first = false;
                        Quote(b, kv.Key is string ks ? "s:" + ks : "n:" + ((double)kv.Key).ToString("R", CultureInfo.InvariantCulture));
                        b.Append(':');
                        Write(b, kv.Value);
                    }
                    b.Append('}');
                    break;
            }
        }

        private static void Quote(StringBuilder b, string s)
        {
            b.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            b.Append('"');
        }

        public static object ReadJson(string text, ref int at, int depth)
        {
            int entries = 0, bytes = 0;
            return ReadJson(text, ref at, depth, ref entries, ref bytes);
        }

        private static object ReadJson(string text, ref int at, int depth, ref int entries, ref int bytes)
        {
            if (depth > StoreDepth) throw new FormatException("too deep");
            Skip(text, ref at);
            if (at >= text.Length) throw new FormatException("ends early");
            char c = text[at];
            if (c == '{')
            {
                if (depth >= StoreDepth) throw new FormatException($"tables nest deeper than {StoreDepth}");
                at++;
                var d = new Dictionary<object, object>();
                Skip(text, ref at);
                if (at < text.Length && text[at] == '}') { at++; return d; }
                while (true)
                {
                    if (++entries > StoreEntries) throw new FormatException($"more than {StoreEntries} entries");
                    Skip(text, ref at);
                    string key = ReadString(text, ref at);
                    Skip(text, ref at);
                    if (at >= text.Length || text[at] != ':') throw new FormatException("':' expected");
                    at++;
                    object value = ReadJson(text, ref at, depth + 1, ref entries, ref bytes);
                    if (key.StartsWith("s:", StringComparison.Ordinal))
                    {
                        string k = key.Substring(2);
                        bytes += k.Length;
                        if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB");
                        d[k] = value;
                    }
                    else if (key.StartsWith("n:", StringComparison.Ordinal)
                        && double.TryParse(key.Substring(2), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                        && !double.IsNaN(n) && !double.IsInfinity(n))
                    {
                        bytes += 8;
                        if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB");
                        d[n] = value;
                    }
                    Skip(text, ref at);
                    if (at < text.Length && text[at] == ',') { at++; continue; }
                    if (at < text.Length && text[at] == '}') { at++; return d; }
                    throw new FormatException("',' or '}' expected");
                }
            }
            if (c == '"')
            {
                string s = ReadString(text, ref at);
                bytes += s.Length;
                if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB");
                return s;
            }
            if (string.CompareOrdinal(text, at, "true", 0, 4) == 0) { at += 4; bytes += 1; if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB"); return true; }
            if (string.CompareOrdinal(text, at, "false", 0, 5) == 0) { at += 5; bytes += 1; if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB"); return false; }
            int start = at;
            while (at < text.Length && "+-0123456789.eE".IndexOf(text[at]) >= 0) at++;
            if (!double.TryParse(text.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double num)
                || double.IsNaN(num) || double.IsInfinity(num))
                throw new FormatException("a value expected");
            bytes += 8;
            if (bytes > StoreBytes) throw new FormatException($"over {StoreBytes / 1024} KiB");
            return num;
        }

        private static void Skip(string text, ref int at) { while (at < text.Length && char.IsWhiteSpace(text[at])) at++; }

        private static string ReadString(string text, ref int at)
        {
            if (at >= text.Length || text[at] != '"') throw new FormatException("'\"' expected");
            at++;
            var b = new StringBuilder();
            while (at < text.Length && text[at] != '"')
            {
                char c = text[at++];
                if (c != '\\') { b.Append(c); continue; }
                if (at >= text.Length) break;
                char e = text[at++];
                switch (e)
                {
                    case '"': case '\\': case '/': b.Append(e); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'u':
                        if (at + 4 > text.Length) throw new FormatException("incomplete \\u escape");
                        b.Append((char)int.Parse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        at += 4;
                        break;
                    default: throw new FormatException("unknown escape");
                }
            }
            if (at >= text.Length) throw new FormatException("an open string");
            at++;
            return b.ToString();
        }

        // ---- reading specs ---------------------------------------------------------------------------------------------

        private static string Positional(Table t, int i)
        {
            var v = t.Get(i);
            return v.IsNil() ? "" : v.ToPrintString();
        }

        private static string Text(Table t, string key, string fallback)
        {
            var v = t.Get(key);
            return v.IsNil() ? fallback : v.ToPrintString();
        }

        private static double Number(Table t, string key, double fallback) => Number(t.Get(key), key, fallback);
        private static double Number(Table t, int i, double fallback)
        {
            var v = t.Get(i);
            if (v.IsNil()) return fallback;
            if (v.CastToNumber() is double d && !double.IsNaN(d)) return d;
            throw new ScriptRuntimeException($"ffxu.ui: 'value {i}' must be a number");
        }

        private static double Number(DynValue v, string what, double fallback)
        {
            if (v.IsNil()) return fallback;
            if (v.CastToNumber() is double d && !double.IsNaN(d)) return d;
            throw new ScriptRuntimeException($"ffxu.ui: '{what}' must be a number");
        }

        private static double Clamp(double v, double lo, double hi) => double.IsNaN(v) || v < lo ? lo : v > hi ? hi : v;

        private static int Choice(Table t, string key, string[] names, int fallback, Where where)
        {
            var v = t.Get(key);
            if (v.IsNil()) return fallback;
            int i = v.Type == DataType.String ? Array.IndexOf(names, v.String) : -1;
            if (i < 0) throw new ScriptRuntimeException($"{where.Format()}: {key} must be one of {string.Join(", ", names)}");
            return i;
        }

        private static uint Color(Table t, string key, Where where)
        {
            var v = t.Get(key);
            if (v.IsNil()) return 0;
            if (v.Type == DataType.String && ModColors.TryParse(v.String, out uint rgba)) return rgba;
            throw new ScriptRuntimeException($"{where.Format()}: {key} must be #rgb, #rrggbb, #rrggbbaa or one of {ModColors.Names}");
        }

        private static DynValue Function(Table t, string key, Where where)
        {
            var v = t.Get(key);
            if (v.IsNil()) return null;
            if (v.Type != DataType.Function && v.Type != DataType.ClrFunction) throw new ScriptRuntimeException($"{where.Format()}: {key} must be a function");
            return v;
        }

        /// <summary>The window's places: "password" is mod API 17 (lane B355), "sphere" (the compilation sphere's own screen) API 18 (lane B365).</summary>
        private static ModShow Show(Table spec, int api)
        {
            // Lane B422: "pc_menu" (over FFXU's Esc menu) is mod API 35.
            bool allowPassword = api >= 17, allowSphere = api >= 18, allowPc = api >= 35;
            var v = spec.Get("show");
            if (v.IsNil()) return ModShow.Field | ModShow.Battle;
            var show = ModShow.None;
            if (v.Type == DataType.String) show = ShowName(v.String, allowPassword, allowSphere, allowPc);
            else if (v.Type == DataType.Table)
            {
                int n = v.Table.Length;
                if (n > 16) throw Bad(allowPassword, allowSphere, allowPc);
                for (int i = 1; i <= n; i++)
                    show |= v.Table.Get(i).Type == DataType.String
                        ? ShowName(v.Table.Get(i).String, allowPassword, allowSphere, allowPc)
                        : throw Bad(allowPassword, allowSphere, allowPc);
            }
            else throw Bad(allowPassword, allowSphere, allowPc);
            return show;

            static ScriptRuntimeException Bad(bool pw, bool sphere, bool pc) =>
                new ScriptRuntimeException("ffxu.ui.window: show must be \"field\", \"battle\", \"menus\""
                    + (pw ? ", \"password\"" : "") + (sphere ? ", \"sphere\"" : "") + (pc ? ", \"pc_menu\"" : "")
                    + ", \"always\" or a table of them");
            static ModShow ShowName(string s, bool pw, bool sphere, bool pc) => s switch
            {
                "field" => ModShow.Field, "battle" => ModShow.Battle, "menus" => ModShow.Menus, "always" => ModShow.Always,
                "password" when pw => ModShow.Password,
                "sphere" when sphere => ModShow.Sphere,
                "pc_menu" when pc => ModShow.PcMenu,
                _ => throw Bad(pw, sphere, pc),
            };
        }
    }
}
