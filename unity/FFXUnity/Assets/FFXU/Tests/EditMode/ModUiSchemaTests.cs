// FFXU (lane ui-api66-foundations): the one table of what a mod's window may say at mod API 66 (Runtime/Modding/ModUiSchema.cs),
// the check of a whole spec against it before anything is drawn, the log line for a field nobody reads, and the ask rule.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModUiSchemaTests
    {
        private readonly List<string> _log = new List<string>();
        private ModUiUnknownFields _unknown;
        private ModUiSpecCheck _check;

        [SetUp]
        public void Fresh()
        {
            _log.Clear();
            _unknown = new ModUiUnknownFields(_log.Add);
            _check = new ModUiSpecCheck();
        }

        private static Table Lua(string table) => new Script(CoreModules.Preset_HardSandbox).DoString("local fn = function() end\nreturn " + table).Table;

        /// <summary>The error of a window 'w' with this spec, or null when it is good.</summary>
        private string Window(string spec) => _check.Check("w", Lua(spec), _unknown) ? null : _check.Error;
        /// <summary>The same for a window with these items.</summary>
        private string Items(string items) => Window("{ items = { " + items + " } }");

        private void Good(string items)
        {
            Assert.That(Items(items), Is.Null, items);
            Assert.That(_log, Is.Empty, items);
        }

        // ---- the table -------------------------------------------------------------------------------------------------

        [Test]
        public void TheOlderKindsAreTheOnesTheHostReadsAndInItsOrder()
        {
            var names = (string[])typeof(ModHost).GetField("KindNames", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            Assert.That(names, Is.Not.Null, "ModHost.KindNames");
            var kinds = (ModItemKind[])Enum.GetValues(typeof(ModItemKind));
            Assert.That(kinds.Select(k => k.ToString()), Is.EqualTo(Enum.GetNames(typeof(ModUiKind))), "an item is one of the schema's kinds");
            var older = kinds.Take(names.Length).ToArray();
            Assert.That(older.Last(), Is.EqualTo(ModItemKind.TextInput), "the mods below API 66 have those up to text_input");
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(ModUiSchema.TryKind(names[i], out var kind), Is.True, names[i]);
                Assert.That((int)kind.Kind, Is.EqualTo((int)older[i]), names[i] + ": a kind casts to the item's");
                Assert.That(kind.Name, Is.EqualTo(names[i]));
            }
            var all = (ModUiKind[])Enum.GetValues(typeof(ModUiKind));
            Assert.That(ModUiSchema.Kinds.Select(k => k.Kind), Is.EqualTo(all), "one entry a kind");
            Assert.That(all.Skip(names.Length).Select(k => ModUiSchema.Of(k).Name),
                Is.EqualTo(new[] { "checkbox", "choice", "number", "line", "columns" }), "what API 66 adds");
        }

        [Test]
        public void AKindHasOneNameAndItIsExact()
        {
            Assert.That(ModUiSchema.TryKind("flow", out var flow), Is.True);
            Assert.That(flow, Is.SameAs(ModUiSchema.Of(ModUiKind.Flow)));
            Assert.That(ModUiSchema.TryKind("chart", out _), Is.False, "the requirements have no such kind");
            Assert.That(Items("{ 'chart', { nodes = {} } }"), Does.StartWith("window 'w', item #1: there is no kind 'chart' (text, row, "));
            Assert.That(ModUiSchema.TryKind("Text", out _), Is.False);
        }

        // API-REQUIREMENTS 6.3. Positions are written as "2:label"; id, disabled and help are every kind's.
        [TestCase("text", "2:text align bold color role size wrap")]
        [TestCase("row", "2:label 3:value bold color highlight size")]
        [TestCase("bar", "2:fill color height label value")]
        [TestCase("image", "2:file height width")]
        [TestCase("button", "2:label color on_click role")]
        [TestCase("list", "2:rows on_select selected")]
        [TestCase("space", "2:height")]
        [TestCase("tabs", "2:tabs on_click selected style")]
        [TestCase("section", "2:label collapsed color grow hint items max_height on_toggle stick_to_end width")]
        [TestCase("cards", "2:rows max_height on_select selected")]
        [TestCase("table", "2:columns 3:rows max_height on_select size")]
        [TestCase("flow", "2:graph")]
        [TestCase("text_input", "2:label focus max on_change on_submit password placeholder value width")]
        [TestCase("checkbox", "2:label on_change value")]
        [TestCase("choice", "2:label on_change options value")]
        [TestCase("number", "2:label format max min on_change slider step value")]
        [TestCase("line", "align items")]
        [TestCase("columns", "items")]
        public void AKindTakesTheseFields(string name, string fields)
        {
            Assert.That(ModUiSchema.TryKind(name, out var kind), Is.True);
            var own = kind.Fields.All.Select(f => f.Position > 0 ? f.Position + ":" + f.Name : f.Name)
                .Where(n => n != "id" && n != "disabled" && n != "help").OrderBy(n => n, StringComparer.Ordinal);
            Assert.That(string.Join(" ", own), Is.EqualTo(fields));
            foreach (string every in new[] { "id", "disabled", "help" }) Assert.That(kind.Fields.Named(every), Is.Not.Null, every);
        }

        [Test]
        public void AWindowTakesTheFieldsTheHostReadsAndTheNewOnes()
        {
            Assert.That(string.Join(" ", ModUiSchema.Window.All.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal)), Is.EqualTo(
                "anchor area avoid_hud bare closable close_setting collapsed collapsible drag_x drag_y draggable follow height items keys layer "
                + "max_height max_width min_height min_width on_close on_fold on_key on_move preset remember resizable show size_h size_w style title width x y"));
            var anchors = (string[])typeof(ModHost).GetField("AnchorNames", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            Assert.That(ModUiSchema.Window.Named("anchor").Names, Is.EqualTo(anchors), "the host's own anchors");
        }

        [Test]
        public void ARoleTheTableAllowsIsOneTheThemeHas()
        {
            foreach (var kind in new[] { ModUiKind.Text, ModUiKind.Button })
                foreach (string role in ModUiSchema.Of(kind).Fields.Named("role").Names)
                    Assert.That(ModUiTheme.TryRole(role, out _), Is.True, role);
            Assert.That(ModUiSchema.Of(ModUiKind.Button).Fields.Named("role").Names, Is.EqualTo(new[] { "primary", "danger" }));
        }

        [Test]
        public void ANumberFieldKnowsItsRange()
        {
            var x = ModUiSchema.Window.Named("x");
            Assert.That((x.Clamp(-9999), x.Clamp(12.5), x.Clamp(9999)), Is.EqualTo((-4000.0, 12.5, 4000.0)));
            Assert.That(x.Clamp(double.NaN), Is.EqualTo(-4000.0), "as the host's own clamp");
        }

        // ---- good specs --------------------------------------------------------------------------------------------------

        // API-REQUIREMENTS 6.6, the four examples: a HUD counter, a settings window, a list with its detail, a room.
        [TestCase(@"{ title = 'Battles', anchor = 'top_left', y = 56, width = 220, show = 'field', avoid_hud = true,
            draggable = true, closable = true, remember = true, items = {
              { 'row', 'Fought', 3 }, { 'row', 'Won', 2, color = 'good', help = 'Fled and lost battles do not count.' } } }")]
        [TestCase(@"{ title = 'Label options', width = 340, show = 'field', draggable = true, closable = true, items = {
              { 'checkbox', 'Show HP', id = 'hp', value = true, on_change = fn },
              { 'number', 'Size', id = 'size', value = 100, min = 50, max = 200, step = 5, slider = true, format = '%d%%', on_change = fn },
              { 'choice', 'Side', id = 'side', value = 'left', on_change = fn,
                options = { { id = 'left', label = 'Left' }, { id = 'right', label = 'Right' } } },
              { 'line', align = 'right', items = { { 'button', 'Defaults', id = 'reset', on_click = fn } } } } }")]
        [TestCase(@"{ title = 'Rules', width = 540, show = 'field', closable = true, items = { { 'columns', items = {
              { 'section', width = 180, items = { { 'list', { { id = 'r1', label = 'Heal' }, { id = 'r2', label = 'Steal' } }, id = 'list',
                selected = 'r1', on_select = fn } } },
              { 'section', grow = 1, items = {
                { 'text_input', 'Name', id = 'name:r1', value = 'Heal', max = 24, on_change = fn },
                { 'number', 'HP below %', id = 'below:r1', value = 40, min = 1, max = 99, on_change = fn },
                { 'button', 'Delete', id = 'delete', role = 'danger', on_click = fn } } } } } } }")]
        [TestCase(@"{ title = 'Room', width = 420, show = 'field', draggable = true, closable = true, items = {
              { 'row', 'Code', 'ABCD', color = 'gold' }, { 'button', 'Copy code', id = 'copy', on_click = fn },
              { 'section', 'Chat', id = 'chat', max_height = 220, stick_to_end = true, items = { { 'text', 'Rikku: hi' } } },
              { 'text_input', id = 'say', placeholder = 'Say something', max = 200, on_submit = fn } } }")]
        public void TheExamplesOfTheRequirementsAreGood(string spec)
        {
            Assert.That(Window(spec), Is.Null);
            Assert.That(_log, Is.Empty);
        }

        [Test]
        public void EveryFieldOfEveryKindIsReadWithoutAWord()
        {
            Good(@"{ 'text', 'Hello', id = 'a', size = 18, color = 'gold', bold = true, align = 'center', role = 'heading', wrap = false, help = 'h', disabled = true }");
            Good("{ 'row', 'Battles', '3', size = 15, color = '#fff', bold = false, highlight = true }");
            Good("{ 'bar', 0.75, label = 'HP', value = '390/520', color = 'hp', height = 5 }");
            Good("{ 'image', 'icon.png', height = 32, width = 32 }");
            Good("{ 'button', 'Go', color = '#12345678', role = 'primary', on_click = fn }");
            Good("{ 'list', { 'one', 2, { id = 'c', label = 'three', disabled = true } }, id = 'l', selected = 2, on_select = fn }");
            Good("{ 'space', 8 }, { 'space' }");
            Good("{ 'tabs', { { id = 'x', label = 'X', active = true, disabled = false, color = 'mp' }, { label = 'Y' } }, id = 't', selected = 'x', style = 'chips', on_click = fn }");
            Good("{ 'section', 'Head', id = 's', collapsed = true, hint = '3', color = 'accent', on_toggle = fn, max_height = 90, stick_to_end = true, width = 100, grow = 1 }");
            Good(@"{ 'cards', { { id = 'c1', label = 'l', disabled = true, badge = 'S', badge_color = 'gold', badge_text_color = 'black', title = 't', mark = 'm',
                mark_color = 'good', sub = 's', muted = true, highlight = false, chips = { 'plain', { text = 'chip', color = 'low', muted = true } } } },
                id = 'c', selected = 'c1', max_height = 300, on_select = fn }");
            Good(@"{ 'table', { 'Name', { label = 'HP', align = 'right', width = 60, grow = 1 } },
                { { 'Tidus', 520, id = 't', color = 'gold', muted = false, highlight = true, disabled = true }, { 'Yuna', { text = 475, color = 'hp', bar = 0.5 } } },
                size = 14, max_height = 200, on_select = fn }");
            Good(@"{ 'flow', { width = 300, height = 100, on_click = fn, path = { 's', 'e' }, nodes = { { id = 's', label = 'Start', shape = 'start', color = 'gold',
                muted = false, w = 100, h = 30 }, { id = 'e', shape = 'end' } }, edges = { { from = 's', to = 'e', label = 'yes', tone = 'good' } } }, id = 'f' }");
            Good("{ 'text_input', 'Name', id = 't', value = 'x', placeholder = 'p', max = 9, width = 120, password = true, focus = true, on_change = fn, on_submit = fn }");
            Good("{ 'choice', 'Side', id = 'c', options = { 'left', 'right' }, value = 'left', on_change = fn }");
            Assert.That(Window(@"{ title = 't', anchor = 'under_minimap', area = 'full', x = 1, y = -2, width = 300, height = 200, show = { 'field', 'pc_menu' }, follow = -1,
                avoid_hud = true, style = 'blitz', collapsible = true, collapsed = false, draggable = true, drag_x = 3, drag_y = 4, max_height = 500, closable = true,
                remember = true, close_setting = 'show', resizable = true, min_width = 100, min_height = 80, max_width = 600, size_w = 200, size_h = 150, layer = 'over',
                preset = 'tool', keys = { Space = fn, F = fn, ['1'] = fn }, on_key = fn, on_move = fn, on_fold = fn, on_close = fn }"), Is.Null);
            Assert.That(_log, Is.Empty);
        }

        // docs/modding.md has it since API 58, and ModTextFields.Place uses it (review 1: the table had left it out)
        [Test]
        public void ATextFieldsWidthIsAFieldTheHostReads()
        {
            Good("{ 'text_input', id = 'a', width = 120, max = 9 }");
            var width = ModUiSchema.Of(ModUiKind.TextInput).Fields.Named("width");
            Assert.That((width.Type, width.Lo, width.Hi), Is.EqualTo((ModUiFieldType.Number, 0.0, 1024.0)), "as the host holds it");
        }

        [Test]
        public void ItemsComeOutFlatWithTheOneThatHoldsThem()
        {
            Assert.That(Items(@"{ 'text', 'a' }, { 'columns', items = { { 'section', id = 's1', items = { { 'line', items = { { 'button', 'b', id = 'go' } } }, { 'text', 'c' } } },
                { 'section', id = 's2' } } }, { 'text', 'd' }"), Is.Null);
            Assert.That(string.Join(" ", _check.Items.Select((i, n) => $"{n}:{ModUiSchema.Of(i.Kind).Name}{(i.Id.Length > 0 ? "=" + i.Id : "")}<{i.Parent}")),
                Is.EqualTo("0:text<-1 1:columns<-1 2:section=s1<1 3:line<2 4:button=go<3 5:text<2 6:section=s2<1 7:text<-1"));
            Assert.That(_check.Items[4].Spec.Get(2).String, Is.EqualTo("b"));
            _check.Clear();
            Assert.That(_check.Items, Is.Empty, "a stopped mod's tables are not kept");
        }

        // ---- bad specs ---------------------------------------------------------------------------------------------------

        [TestCase("{ 'checkbox', 'x', id = 'hp', value = 1 }", "window 'w', item 'hp' (#1): 'value' must be true or false")]
        [TestCase("{ 'text', 'a' }, { 'text', 'b', size = 'big' }", "window 'w', item #2: 'size' must be a number")]
        [TestCase("{ 'text', 'a', size = 0/0 }", "window 'w', item #1: 'size' must be a number")]
        [TestCase("{ 'text', true }", "window 'w', item #1: value 2 (its text) must be text")]
        [TestCase("{ 'text', 'a', role = 'primary' }", "window 'w', item #1: 'role' must be one of heading, note, good, warn, muted")]
        [TestCase("{ 'button', 'a', on_click = 'go' }", "window 'w', item #1: 'on_click' must be a function")]
        [TestCase("{ 'button', 'a', role = 'heading' }", "window 'w', item #1: 'role' must be one of primary, danger")]
        [TestCase("{ 'button', 'a', disabled = 0 }", "window 'w', item #1: 'disabled' must be true or false")]
        [TestCase("{ 'button', 'a', id = 7 }", "window 'w', item #1: 'id' must be text of 1 to 64 characters")]
        [TestCase("{ 'button', 'a', id = '' }", "window 'w', item #1: 'id' must be text of 1 to 64 characters")]
        [TestCase("{ 'list' }", "window 'w', item #1: value 2 (its rows) is missing")]
        [TestCase("{ 'list', 'one' }", "window 'w', item #1: value 2 (its rows) must be a table")]
        [TestCase("{ 'list', { 'a', true } }", "window 'w', item #1, row 2: must be text or a table")]
        [TestCase("{ 'list', { { id = 'a', label = {} } }, id = 'l' }", "window 'w', item 'l' (#1), row 1: 'label' must be text")]
        [TestCase("{ 'list', { 'a' }, selected = true }", "window 'w', item #1: 'selected' must be a row's number or its id")]
        [TestCase("{ 'cards', { 'a' } }", "window 'w', item #1, card 1: must be a table")]
        [TestCase("{ 'cards', { { chips = { { text = {} } } } } }", "window 'w', item #1, card 1, chip 1: 'text' must be text")]
        [TestCase("{ 'table', {}, {} }", "window 'w', item #1: value 2 (its columns) needs a column")]
        [TestCase("{ 'table', { ' ' }, {} }", "window 'w', item #1, column 1: has no label")]
        [TestCase("{ 'table', { { label = '' } }, {} }", "window 'w', item #1, column 1: has no label")]
        [TestCase("{ 'table', { 'A' }, { { 'x' }, { { bar = 'half' } } } }", "window 'w', item #1, row 2, cell 1: 'bar' must be a number")]
        [TestCase("{ 'text_input', 'Name' }", "window 'w', item #1: a text_input needs an id: what it holds is kept by it")]
        [TestCase("{ 'checkbox', 'x' }", "window 'w', item #1: a checkbox needs an id: what it holds is kept by it")]
        [TestCase("{ 'choice', 'x', options = {} }", "window 'w', item #1: a choice needs an id: what it holds is kept by it")]
        [TestCase("{ 'number', 'x' }", "window 'w', item #1: a number needs an id: what it holds is kept by it")]
        [TestCase("{ 'list', { 'a' }, selected = 1 }", "window 'w', item #1: 'selected' needs the item to have an id: what the player changes is kept by it")]
        [TestCase("{ 'cards', { { id = 'a' } }, selected = 'a' }", "window 'w', item #1: 'selected' needs the item to have an id: what the player changes is kept by it")]
        [TestCase("{ 'tabs', { { id = 'a' } }, selected = 'a' }", "window 'w', item #1: 'selected' needs the item to have an id: what the player changes is kept by it")]
        [TestCase("{ 'section', 'Head', collapsed = false }", "window 'w', item #1: 'collapsed' needs the item to have an id: what the player changes is kept by it")]
        [TestCase("{ 'choice', 'x', id = 'c' }", "window 'w', item 'c' (#1): 'options' is missing")]
        [TestCase("{ 'choice', 'x', id = 'c', options = { { label = 'Left' } } }", "window 'w', item 'c' (#1), option 1: 'id' is missing")]
        [TestCase("{ 'choice', 'x', id = 'c', options = { '' } }", "window 'w', item 'c' (#1), option 1: must be text of 1 to 64 characters, which is its id too, or a table like { id =, label = }")]
        [TestCase("{ 'number', 'x', id = 'n', value = 1/0 }", "window 'w', item 'n' (#1): 'value' must be a finite number")]
        [TestCase("{ 'number', 'x', id = 'n', value = 0/0 }", "window 'w', item 'n' (#1): 'value' must be a number")]
        [TestCase("{ 'number', 'x', id = 'n', min = 5, max = 1 }", "window 'w', item 'n' (#1): 'min' must not be over 'max'")]
        [TestCase("{ 'number', 'x', id = 'n', min = -1/0, max = 1/0 }", "window 'w', item 'n' (#1): 'min' must be a finite number")]
        [TestCase("{ 'number', 'x', id = 'n', min = 0, max = 1/0 }", "window 'w', item 'n' (#1): 'max' must be a finite number")]
        [TestCase("{ 'number', 'x', id = 'n', min = 1/0 }", "window 'w', item 'n' (#1): 'min' must be a finite number")]
        [TestCase("{ 'list', { 'a' }, id = 'l', selected = 0/0 }", "window 'w', item 'l' (#1): 'selected' must be a row's number or its id")]
        [TestCase("{ 'cards', { { id = 'a' } }, id = 'l', selected = 0/0 }", "window 'w', item 'l' (#1): 'selected' must be a row's number or its id")]
        [TestCase("{ 'tabs', { { id = 'a' } }, id = 't', selected = 0/0 }", "window 'w', item 't' (#1): 'selected' must be the id of one of its tabs")]
        [TestCase("{ 'choice', 'x', id = 'c', options = { 'a' }, value = 0/0 }", "window 'w', item 'c' (#1): 'value' must be the id of one of its options")]
        [TestCase("{ 'choice', 'x', id = 'c', options = {} }", "window 'w', item 'c' (#1): 'options' needs an option")]
        [TestCase("{ 'number', 'x', id = 'n', step = 0 }", "window 'w', item 'n' (#1): 'step' must be over 0")]
        [TestCase("{ 'number', 'x', id = 'n', slider = true, min = 1 }", "window 'w', item 'n' (#1): a slider needs 'min' and 'max'")]
        [TestCase("{ 'number', 'x', id = 'n', format = '%s' }", "window 'w', item 'n' (#1): 'format' must hold one number, like \"%d%%\" or \"%.1f\"")]
        [TestCase("{ 'line' }", "window 'w', item #1: 'items' is missing")]
        [TestCase("{ 'line', items = 'x' }", "window 'w', item #1: 'items' must be a table")]
        [TestCase("'text'", "window 'w', item #1: must be a table like { \"text\", \"Hello\" }")]
        [TestCase("{ 'flow', { nodes = { { id = 'a' }, { id = 'a' } } } }", "window 'w', item #1, node 2: the id 'a' is used twice")]
        [TestCase("{ 'flow', { nodes = { { id = 'a' } }, edges = { { from = 'a', to = 'b' } } } }", "window 'w', item #1, edge 1: there is no node 'b'")]
        [TestCase("{ 'flow', { edges = {} } }", "window 'w', item #1: 'nodes' is missing")]
        [TestCase("{ 'text', 'x', color = 'purple' }", "window 'w', item #1: 'color' must be #rgb, #rrggbb, #rrggbbaa or one of text, title, accent, gold, hp, mp, low, bad, good, muted, white, black")]
        public void ABadItemIsNamedWithItsWindowAndField(string items, string error) => Assert.That(Items(items), Is.EqualTo(error));

        [Test]
        public void AnUnknownKindIsAnErrorThatListsTheKinds()
        {
            string kinds = "text, row, bar, image, button, list, space, tabs, section, cards, table, flow, text_input, checkbox, choice, number, line, columns";
            Assert.That(Items("{ 'chekbox', 'x', id = 'hp' }"), Is.EqualTo($"window 'w', item 'hp' (#1): there is no kind 'chekbox' ({kinds})"));
            Assert.That(Items("{ text = 'x' }"), Is.EqualTo($"window 'w', item #1: the first value must be its kind ({kinds})"));
        }

        [TestCase("{ anchor = 'middle' }", "window 'w': 'anchor' must be one of top_left, top, top_right, left, center, right, bottom_left, bottom, bottom_right, under_minimap")]
        [TestCase("{ area = 'screen' }", "window 'w': 'area' must be one of safe, full")]
        [TestCase("{ show = 'town' }", "window 'w': 'show' must be one of field, battle, menus, always, password, sphere, pc_menu, or a table of them")]
        [TestCase("{ show = { 'field', 3 } }", "window 'w': 'show' must be one of field, battle, menus, always, password, sphere, pc_menu, or a table of them")]
        [TestCase("{ layer = 'top' }", "window 'w': 'layer' must be one of under, over")]
        [TestCase("{ preset = 'hud' }", "window 'w': 'preset' must be one of tool")]
        [TestCase("{ draggable = 1 }", "window 'w': 'draggable' must be true or false")]
        [TestCase("{ on_close = true }", "window 'w': 'on_close' must be a function")]
        [TestCase("{ items = 3 }", "window 'w': 'items' must be a table")]
        [TestCase("{ keys = fn }", "window 'w': 'keys' must be a table like { Space = fn }")]
        [TestCase("{ keys = { Spcae = fn } }", "window 'w': 'keys': 'Spcae' is not a key name (H, F5, Numpad7, ...)")]
        [TestCase("{ keys = { fn } }", "window 'w': 'keys' must be a table like { Space = fn }")]
        [TestCase("{ keys = { Space = 'x' } }", "window 'w': 'keys': Space must be a function")]
        [TestCase("{ keys = { Space = fn, space = fn } }", "window 'w': 'keys': 'Space' and 'space' are the same key")]
        [TestCase("{ keys = { ['1'] = fn, Digit1 = fn } }", "window 'w': 'keys': '1' and 'Digit1' are the same key")]
        [TestCase("{ keys = { F = fn, [' f '] = fn } }", "window 'w': 'keys': 'F' and ' f ' are the same key")]
        [TestCase("{ keys = { Escape = fn } }", "window 'w': 'keys': Escape is the player's way out, so no window gets it")]
        [TestCase("{ keys = { F = fn, escape = fn } }", "window 'w': 'keys': Escape is the player's way out, so no window gets it")]
        [TestCase("{ close_setting = 'show' }", "window 'w': 'close_setting' needs a [×]: a title and closable = true, on a window that is not bare")]
        [TestCase("{ title = 't', close_setting = 'show', preset = 'tool', bare = true }", "window 'w': 'close_setting' needs a [×]: a title and closable = true, on a window that is not bare")]
        [TestCase("{ resizable = true }", "window 'w': 'resizable' needs a title, on a window that is not bare and does not follow a battler")]
        [TestCase("{ title = 't', follow = 2, resizable = true }", "window 'w': 'resizable' needs a title, on a window that is not bare and does not follow a battler")]
        [TestCase("{ title = 't', resizable = true, min_width = 300, max_width = 200 }", "window 'w': 'min_width' must not be over 'max_width'")]
        [TestCase("{ title = 't', resizable = true, min_height = 300, max_height = 200 }", "window 'w': 'min_height' must not be over 'max_height'")]
        [TestCase("{ bare = true, on_key = fn }", "window 'w': a bare window has nothing to press, so it takes no 'on_key' or 'keys'")]
        [TestCase("{ bare = true, items = { { 'text', 'a' }, { 'button', 'b', id = 'go' } } }", "window 'w', item 'go' (#2): a bare window has nothing to press, so it takes no button")]
        public void ABadWindowIsNamedWithItsField(string spec, string error) => Assert.That(Window(spec), Is.EqualTo(error));

        [Test]
        public void WithoutStateNoIdIsNeeded()
        {
            Good("{ 'list', { 'a' } }, { 'tabs', { { id = 'a' } } }, { 'cards', { {} } }, { 'section', 'Head' }");
            Good("{ 'section', collapsed = true, items = { { 'text', 'a' } } }"); // no label, no head: there is nothing the player could fold
        }

        [Test]
        public void ABareWindowTakesAPlainGroupAndAToolPresetHasACloseBox()
        {
            Assert.That(Window("{ bare = true, items = { { 'section', items = { { 'text', 'a' } } } } }"), Is.Null, "a section with no label has no head to press");
            Assert.That(Window("{ bare = true, items = { { 'section', 'Head' } } }"), Does.EndWith("it takes no section"));
            Assert.That(Window("{ title = 't', preset = 'tool', close_setting = 'show' }"), Is.Null);
            Assert.That(Window("{ title = 't', resizable = true, min_height = 300, max_height = 0 }"), Is.Null, "0 is no cap (API 28)");
        }

        [Test]
        public void TheSameKeyInTwoWindowsIsNotTwice()
        {
            for (int i = 0; i < 3; i++)
            {
                Assert.That(Window("{ keys = { Space = fn, F = fn } }"), Is.Null);
                Assert.That(Window("{ keys = { space = fn, ['1'] = fn, Numpad1 = fn } }"), Is.Null, "the number row's 1 is not the keypad's");
            }
        }

        [Test]
        public void AWindowNeedsAnIdOfOneTo64Characters()
        {
            var spec = Lua("{}");
            foreach (string bad in new[] { "", null, new string('x', 65) })
            {
                Assert.That(_check.Check(bad, spec, _unknown), Is.False);
                Assert.That(_check.Error, Is.EqualTo("a window's id must be text of 1 to 64 characters"));
            }
            Assert.That(_check.Check(new string('x', 64), spec, _unknown), Is.True);
        }

        // 6.5: "read and check the whole spec before changing the window"
        [Test]
        public void ABadItemAtTheEndRefusesTheWholeSpecAndLeavesItAsItWas()
        {
            var spec = Lua("{ title = 'New', x = 5, items = { { 'text', 'a' }, { 'columns', items = { { 'section', items = { { 'text', 'b', size = {} } } } } } } }");
            Assert.That(_check.Check("w", spec, _unknown), Is.False);
            Assert.That(_check.Error, Is.EqualTo("window 'w', item #4: 'size' must be a number"), "the number counts what containers hold, as the flat list does");
            Assert.That(_check.Items, Is.Empty, "nothing of a bad spec is handed on");
            Assert.That((spec.Get("title").String, spec.Get("x").Number, spec.Get("items").Table.Length), Is.EqualTo(("New", 5.0, 2)));
            Assert.That(_check.Check("w", Lua("{ items = { { 'text', 'a' } } }"), _unknown), Is.True, "the next one starts clean");
            Assert.That(_check.Error, Is.Null);
        }

        [Test]
        public void ARepeatedItemIdIsAnErrorWhereverTheTwoSit()
        {
            Assert.That(Items("{ 'text', 'a', id = 'x' }, { 'row', 'b', id = 'x' }"), Is.EqualTo("window 'w', item 'x' (#2): the id 'x' is used twice (item #1 has it)"));
            Assert.That(Items("{ 'section', id = 'x', items = { { 'line', items = { { 'button', 'b', id = 'x' } } } } }"),
                Is.EqualTo("window 'w', item 'x' (#3): the id 'x' is used twice (item #1 has it)"));
            Good("{ 'text', 'a' }, { 'text', 'b' }"); // no id is not an id
            Good("{ 'list', { { id = 'x' } }, id = 'x' }"); // a row's id is the row's own
            Assert.That(_check.Check("other", Lua("{ items = { { 'text', 'a', id = 'x' } } }"), _unknown), Is.True, "another window has its own ids");
        }

        [Test]
        public void ARepeatedRowIdIsAnErrorButTwoEqualLinesAreNot()
        {
            Assert.That(Items("{ 'list', { { id = 'a' }, 'x', { id = 'a' } } }"), Is.EqualTo("window 'w', item #1, row 3: the id 'a' is used twice"));
            Assert.That(Items("{ 'tabs', { { id = 'a' }, { id = 'a' } } }"), Is.EqualTo("window 'w', item #1, tab 2: the id 'a' is used twice"));
            Assert.That(Items("{ 'choice', 's', id = 'c', options = { 'left', { id = 'left' } } }"), Is.EqualTo("window 'w', item 'c' (#1), option 2: the id 'left' is used twice"));
            Good("{ 'list', { 'hi', 'hi' } }, { 'list', { { id = 'a' } } }, { 'cards', { { id = 'a' } } }");
        }

        [Test]
        public void ContainersHoldOnlyWhatTheyMay()
        {
            var fill = new Dictionary<string, string>
            {
                ["list"] = ", {}", ["tabs"] = ", {}", ["cards"] = ", {}", ["table"] = ", { 'A' }, {}", ["flow"] = ", { nodes = {} }", ["text_input"] = ", id = 'i'",
                ["checkbox"] = ", id = 'i'", ["choice"] = ", id = 'i', options = { 'a' }", ["number"] = ", id = 'i'", ["line"] = ", items = {}", ["columns"] = ", items = {}",
            };
            int refused = 0;
            foreach (var child in ModUiSchema.Kinds)
            {
                string item = "{ '" + child.Name + "'" + (fill.TryGetValue(child.Name, out string more) ? more : "") + " }";
                bool container = child.Name == "section" || child.Name == "line" || child.Name == "columns";
                Assert.That(Items(item), Is.Null, child.Name + " at the top");
                foreach (var (holder, allowed, holds) in new[]
                {
                    ("columns", child.Name == "section", "columns hold sections"),
                    ("section", !container || child.Name == "line", "a section holds items and lines"),
                    ("line", !container, "a line holds single items"),
                })
                {
                    string error = Items("{ '" + holder + "', items = { " + item + " } }");
                    if (!allowed) refused++;
                    Assert.That(error, Is.EqualTo(allowed ? null : $"window 'w', item {(item.Contains("id = 'i'") ? "'i' (#2)" : "#2")}: {holds}, not a {child.Name}"),
                        child.Name + " in " + holder);
                }
            }
            Assert.That(refused, Is.EqualTo(17 + 2 + 3));
        }

        [Test]
        public void ATableThatHoldsItselfEnds()
        {
            var spec = Lua("(function() local s = { 'section' } s.items = { s } return { items = { s } } end)()");
            Assert.That(_check.Check("w", spec, _unknown), Is.False);
            Assert.That(_check.Error, Is.EqualTo("window 'w', item #2: a section holds items and lines, not a section"));
        }

        private static string Many(int n, string item = "{ 'text', 'a' }") => string.Join(", ", Enumerable.Repeat(item, n));

        [Test]
        public void AWindowHolds48ItemsAnd160WithTheirChildren()
        {
            Assert.That((ModUiSchema.MaxTopItems, ModUiSchema.MaxAllItems), Is.EqualTo((ModHost.MaxItems, 160)));
            Assert.That(Items(Many(48)), Is.Null);
            Assert.That(Items(Many(49)), Is.EqualTo("window 'w': 49 items, and a window has 48 at most (160 with those in sections, lines and columns)"));
            Assert.That(Items("{ 'section', items = { " + Many(159) + " } }"), Is.Null);
            Assert.That(_check.Items.Count, Is.EqualTo(160));
            Assert.That(Items("{ 'section', items = { " + Many(160) + " } }"), Is.EqualTo("window 'w': over 160 items, those in sections, lines and columns counted"));
        }

        // rule 6: "Unknown fields and cut rows are reported". Not an error: a long list still shows its first rows.
        [Test]
        public void RowsPastTheCapAreCutAndTheModIsToldOnce()
        {
            string list = "{ 'list', { " + Many(ModHost.MaxListRows, "'x'") + ", 'more', true }, id = 'l' }";
            for (int i = 0; i < 3; i++) Assert.That(Items(list), Is.Null);
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 'l' (#1): value 2 (its rows) has 66, and only the first 64 are read" }));
            Assert.That(Items("{ 'space' }, " + list.Replace("id = 'l'", "id = 'm'")), Is.Null);
            Assert.That(_log.Last(), Is.EqualTo("window 'w', item 'm' (#2): value 2 (its rows) has 66, and only the first 64 are read"), "another list is told by itself");
        }

        [Test]
        public void TheViewIsToldHowManyRowsAreCut()
        {
            int[] Cut(string items) { Assert.That(Items(items), Is.Null, items); return _check.Items.Select(i => i.Cut).ToArray(); }
            Assert.That(Cut("{ 'list', { " + Many(80, "'x'") + " } }, { 'list', { 'x' } }, { 'text', 'a' }"), Is.EqualTo(new[] { 16, 0, 0 }), "for its \"16 more\" line");
            Assert.That(Cut("{ 'cards', { " + Many(ModHost.MaxCards + 3, "{}") + " } }"), Is.EqualTo(new[] { 3 }));
            Assert.That(Cut("{ 'tabs', { " + Many(ModHost.MaxTabs + 1, "{}") + " } }"), Is.EqualTo(new[] { 1 }));
            Assert.That(Cut("{ 'table', { 'A' }, { " + Many(ModHost.MaxTableRows + 2, "{ 1 }") + " } }"), Is.EqualTo(new[] { 2 }));
            Assert.That(Cut("{ 'choice', id = 'c', options = { " + string.Join(", ", Enumerable.Range(0, 70).Select(i => "'o" + i + "'")) + " } }"), Is.EqualTo(new[] { 6 }));
            Assert.That(Cut("{ 'list', { " + Many(64, "'x'") + " } }"), Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void WhatElseIsCutIsToldToo()
        {
            Assert.That(Items("{ 'cards', { { chips = { " + Many(9, "'c'") + " } }, { chips = { " + Many(9, "'c'") + " } } }, id = 'c' }"), Is.Null);
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 'c' (#1), card 1: 'chips' has 9, and only the first 6 are read" }), "once, not once a card");
            Assert.That(_check.Items[0].Cut, Is.EqualTo(0), "no card is cut");
            Fresh();
            Assert.That(Items("{ 'table', { " + Many(10, "'A'") + " }, { { " + Many(10, "1") + " } }, id = 't' }"), Is.Null);
            Assert.That(_log, Is.EqualTo(new[]
            {
                "window 'w', item 't' (#1): value 2 (its columns) has 10, and only the first 8 are read",
                "window 'w', item 't' (#1), row 1: has 10 cells, and only the first 8 are read",
            }));
        }

        [Test]
        public void APickAmongTheCutRowsIsToldAsSuch()
        {
            string options = string.Join(", ", Enumerable.Range(1, 70).Select(i => "'o" + i + "'"));
            Assert.That(Items("{ 'choice', id = 'c', options = { " + options + " }, value = 'o70' }"), Is.Null);
            Assert.That(_log.Last(), Is.EqualTo("window 'w', item 'c' (#1): 'value': there is no option 'o70' among the 64 that are read"));
        }

        [Test]
        public void AnEdgeOfACutGraphMayNameANodeThatIsGone()
        {
            string Graph(int nodes) => "{ 'flow', { nodes = { " + string.Join(", ", Enumerable.Range(0, nodes).Select(i => "{ id = 'n" + i + "' }"))
                + " }, edges = { { from = 'n0', to = 'n" + nodes + "' } } } }";
            Assert.That(Items(Graph(3)), Does.EndWith("edge 1: there is no node 'n3'"));
            Assert.That(Items(Graph(ModHost.MaxFlowNodes + 1)), Is.Null, "the host drops the edge with the node (B464)");
            Assert.That(Items(Graph(3)), Is.Not.Null, "and the next graph is whole again");
        }

        // The mod pays: one large table named many times over is work the instruction count does not see.
        [Test]
        public void TheCheckIsPaidForByTheModsBudget()
        {
            var spec = Lua("(function() local rows, items = {}, {} for i = 1, 64 do rows[i] = 'x' end for i = 1, 48 do items[i] = { 'list', rows } end return { items = items } end)()");
            var budget = new ModBudget();
            _check.Budget = budget;
            budget.Begin(1000);
            Assert.That(_check.Check("w", spec, _unknown), Is.True);
            Assert.That(budget.Steps, Is.GreaterThan(48 * 64), "the rows are counted each time they are read");
            budget.End();
        }

        // { cond and item, other } with a nil: everything after it was lost without a word
        [Test]
        public void ANilAmongTheItemsIsAnErrorNotALostWindow()
        {
            Assert.That(Items("{ 'text', 'a' }, nil, { 'text', 'b' }"), Is.EqualTo("window 'w': 'items' has nothing at 2 but something at 3: what follows a nil is lost"));
            Assert.That(Items("{ 'list', { nil, 'b' } }"), Is.EqualTo("window 'w', item #1: value 2 (its rows) has nothing at 1 but something at 2: what follows a nil is lost"));
            Assert.That(Items("{ 'table', { 'A', 'B' }, { { nil, 5 } } }"), Is.EqualTo("window 'w', item #1, row 1: has nothing at 1 but something at 2: what follows a nil is lost"));
        }

        [TestCase("%d", true)]
        [TestCase("%d%%", true)]
        [TestCase("x%.1f px", true)]
        [TestCase("%+5.2g", true)]
        [TestCase("%", false)]
        [TestCase("none", false)]
        [TestCase("%d of %d", false)]
        [TestCase("%999d", false)]
        [TestCase("%s", false)]
        [TestCase("", false)]
        [TestCase("%-+ #0d", true)]
        [TestCase("%05d", true)]
        [TestCase("%12.10f", true)]
        [TestCase("%------d", false)] // Lua takes five flags at most
        [TestCase("%0000000005d", false)]
        [TestCase("%\u0663d", false)] // an Arabic three: a digit to .NET, none to Lua
        [TestCase("%.\u0663f", false)]
        [TestCase("%5.d", false)] // these three are printed as they stand
        [TestCase("%.f", false)]
        [TestCase("%0-5d", false)]
        public void ANumbersFormatHoldsOneNumber(string format, bool good) => Assert.That(ModUiSchema.NumberFormat(format), Is.EqualTo(good));

        [Test]
        public void WhatTheCheckTakesLuasOwnFormatTakesAndShowsTheNumber()
        {
            var script = new Script(CoreModules.Preset_HardSandbox);
            var format = script.Globals.Get("string").Table.Get("format");
            int taken = 0;
            foreach (string flags in new[] { "", "-", "+", " ", "#", "0", "-+ #0", "-+ #+", "00000", "0-", "0+", "------", "000000" })
                foreach (string width in new[] { "", "5", "12", "123" })
                    foreach (string precision in new[] { "", ".", ".0", ".12", ".123" })
                        foreach (char type in "difeEgGsxq")
                        {
                            string f = "%" + flags + width + precision + type;
                            if (!ModUiSchema.NumberFormat(f)) continue;
                            taken++;
                            string shown = null;
                            Assert.DoesNotThrow(() => shown = script.Call(format, f, 3).String, f);
                            Assert.That(shown, Does.Contain("3").And.Not.Contain("%"), f);
                        }
            Assert.That(taken, Is.GreaterThan(300), "the formats a mod would write are among them");
        }

        [Test]
        public void APictureTheHostRefusesIsRefusedBeforeAnythingIsDrawn()
        {
            _check.ImageRefused = file => file == "ok.png" ? null : file + " is missing";
            Assert.That(Items("{ 'image', 'ok.png' }, { 'image' }"), Is.Null);
            Assert.That(Items("{ 'image', 'no.png', id = 'pic' }"), Is.EqualTo("window 'w', item 'pic' (#1): no.png is missing"));
        }

        [Test]
        public void AQuestionIsCheckedByTheSameTable()
        {
            Assert.That(_check.CheckQuestion(Lua("{ title = 'Delete?', text = 'For good.', ok = 'Delete', cancel = 'Keep', danger = true, on_ok = fn, on_cancel = fn }"), _unknown), Is.True);
            Assert.That(_log, Is.Empty);
            foreach (var (spec, error) in new[]
            {
                ("{ on_ok = fn }", "'title' is missing"), ("{ title = 'x' }", "'on_ok' is missing"),
                ("{ title = 'x', on_ok = fn, danger = 'yes' }", "'danger' must be true or false"),
                ("{ title = '', on_ok = fn }", "'title' is blank"), ("{ title = ' ', on_ok = fn }", "'title' is blank"),
                ("{ title = '\\t\\n ', on_ok = fn }", "'title' is blank"), ("{ title = '\\0', on_ok = fn }", "'title' is blank"),
                ("{ title = '\u200b', on_ok = fn }", "'title' is blank"), ("{ title = ' \u200d \u3164', on_ok = fn }", "'title' is blank"),
                ("{ title = '\U000E0044\U000E0045', on_ok = fn }", "'title' is blank"), ("{ title = (' '):rep(300) .. 'x', on_ok = fn }", "'title' is blank"),
            })
            {
                Assert.That(_check.CheckQuestion(Lua(spec), _unknown), Is.False, spec);
                Assert.That(_check.Error, Is.EqualTo("ffxu.ui.confirm: " + error));
            }
            Assert.That(_check.CheckQuestion(Lua("{ title = 7, on_ok = fn }"), _unknown), Is.True, "a number is text, as everywhere in Lua");
            Assert.That(_check.CheckQuestion(Lua("{ title = '\u200bDelete?', on_ok = fn }"), _unknown), Is.True, "there are words in it");
            _check.CheckQuestion(Lua("{ title = 'x', on_ok = fn, colour = 'red' }"), _unknown);
            Assert.That(_log, Is.EqualTo(new[] { "ffxu.ui.confirm: unknown field 'colour'" }));
        }

        // ---- fields nobody reads -----------------------------------------------------------------------------------------

        [Test]
        public void AnUnknownFieldIsLoggedOnceAndTheWindowIsStillGood()
        {
            var spec = Lua("{ title = 'Party', items = { { 'text', 'a' }, { 'text', 'b' }, { 'row', 'HP', 5, id = 'hp', colour = 'gold' } } }");
            for (int i = 0; i < 3; i++) Assert.That(_check.Check("party", spec, _unknown), Is.True, "a warning, not an error");
            Assert.That(_log, Is.EqualTo(new[] { "window 'party', item 'hp' (#3): unknown field 'colour'" }));
            _check.Check("other", spec, _unknown);
            Assert.That(_log.Last(), Is.EqualTo("window 'other', item 'hp' (#3): unknown field 'colour'"), "once a window");
            Assert.That(_log.Count, Is.EqualTo(2));
            _unknown.Clear();
            _check.Check("party", spec, _unknown);
            Assert.That(_log.Count, Is.EqualTo(3), "said again after a reload");
        }

        [Test]
        public void AFieldOfAnotherKindOrPlaceIsUnknownToo()
        {
            Assert.That(Window("{ tilte = 'x', items = { { 'text', 'a', on_click = fn }, { 'text', 'b', 'c' }, { 'checkbox', id = 'c', label = 'x' }, stray = 1 } }"), Is.Null);
            Assert.That(_log, Is.EquivalentTo(new[]
            {
                "window 'w': unknown field 'tilte'", "window 'w': unknown field 'stray' in 'items'", "window 'w', item #1: unknown field 'on_click'",
                "window 'w', item #2: unknown field '3'", "window 'w', item 'c' (#3): unknown field 'label'",
            }));
        }

        [Test]
        public void AFieldRepeatedOnEveryRowOrLineIsOneLineInTheLog()
        {
            Assert.That(Items("{ 'list', { { label = 'a', colour = 1 }, { label = 'b', colour = 1 } }, id = 'l' }, " + Many(40, "{ 'text', 'a', colour = 1 }")), Is.Null);
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 'l' (#1), row 1: unknown field 'colour'", "window 'w', item #2: unknown field 'colour'" }));
        }

        [Test]
        public void OptionsGivenByNameAreNotLostWithoutAWord()
        {
            Assert.That(Items("{ 'choice', 'Side', id = 's', options = { left = 'Left' } }"), Is.EqualTo("window 'w', item 's' (#1): 'options' needs an option"));
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 's' (#1): unknown field 'left' in 'options'" }));
        }

        [TestCase("{ 'choice', 'Side', id = 'x', options = { 'left', { id = 'right' } }, value = @ }", "right", "'value': there is no option 'zz'")]
        [TestCase("{ 'list', { 'zz', { id = 'r1', label = 'zz' } }, id = 'x', selected = @ }", "r1", "'selected': there is no row 'zz'")]
        [TestCase("{ 'cards', { { label = 'zz' }, { id = 'c1' } }, id = 'x', selected = @ }", "c1", "'selected': there is no card 'zz'")]
        [TestCase("{ 'tabs', { { label = 'zz' }, { id = 't1' } }, id = 'x', selected = @ }", "t1", "'selected': there is no tab 'zz'")]
        public void APickThatIsNotThereIsToldOnceAndTheWindowIsStillGood(string item, string there, string line)
        {
            Good(item.Replace("@", "'" + there + "'"));
            for (int i = 0; i < 3; i++) Assert.That(Items(item.Replace("@", "'zz'")), Is.Null, "a row may be gone for a frame: a warning, not an error");
            Assert.That(Items(item.Replace("@", "'zz9'")), Is.Null);
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 'x' (#1): " + line }), "once an item, so a value that goes on changing does not fill the log");
            Assert.That(Items("{ 'space' }, " + item.Replace("@", "'zz'").Replace("id = 'x'", "id = 'y'")), Is.Null);
            Assert.That(_log.Last(), Is.EqualTo("window 'w', item 'y' (#2): " + line), "another item is told by itself");
        }

        // review 2 of ui-api66-foundations, N3: the host gives a tab without an id its number (ModHost.Api28.cs, ReadTabs)
        [Test]
        public void ATabWithoutAnIdIsPickedByItsNumber()
        {
            const string Tabs = "{ 'tabs', { { label = 'A' }, { id = 'mine', label = 'B' }, { label = 'C' } }, id = 't', selected = @ }";
            foreach (string there in new[] { "'1'", "'3'", "3", "'mine'" }) Good(Tabs.Replace("@", there));
            foreach (string not in new[] { "'2'", "2", "'4'", "'0'", "'03'", "' 3'", "'+3'", "1.5", "''" })
            {
                Fresh();
                Assert.That(Items(Tabs.Replace("@", not)), Is.Null, not);
                Assert.That(_log.Count, Is.EqualTo(1), not + ": told");
                Assert.That(_log[0], Does.Contain("'selected': there is no tab '"), not);
            }
        }

        // N4: "1 to the number you own", worked out in play, when the player owns one
        [Test]
        public void ANumberWithOneValueToTakeIsGood()
        {
            Good("{ 'number', 'x', id = 'n', value = 1, min = 1, max = 1 }");
            Good("{ 'number', 'x', id = 'n', value = 1, min = 1, max = 1, slider = true, step = 5 }");
        }

        [Test]
        public void ARowPickedByItsNumberIsNotLookedForAmongTheIds()
        {
            Good("{ 'list', { 'a', 'b' }, id = 'l', selected = 2 }, { 'list', { 'a' }, id = 'm', selected = 0 }, { 'cards', { {} }, id = 'c', selected = 1 }");
            Assert.That(Items("{ 'list', { 'a', 'b' }, id = 'l', selected = 3 }"), Is.Null);
            Assert.That(_log, Is.EqualTo(new[] { "window 'w', item 'l' (#1): 'selected': there is no row '3'" }), "but one past the last is told");
        }

        [Test]
        public void TheLogIsBoundedAndCleanWhateverTheNames()
        {
            var fields = string.Join(", ", Enumerable.Range(0, 200).Select(i => "f" + i + " = 1"));
            Assert.That(Window("{ " + fields + " }"), Is.Null);
            Assert.That(_log.Count, Is.EqualTo(ModUiUnknownFields.MaxLines + 1));
            Assert.That(_log.Last(), Is.EqualTo("more warnings like these are not listed"));
            Fresh();
            Assert.That(Window("{ ['a\\nb" + new string('x', 500) + "'] = 1 }"), Is.Null);
            Assert.That(_log.Single(), Does.StartWith("window 'w': unknown field 'a bxxx").And.Length.LessThan(120));
        }

        [Test]
        public void CheckingTheSameSpecAgainAllocatesNothing()
        {
            var spec = Lua(@"{ title = 'Rules', show = { 'field', 'battle' }, keys = { Space = fn }, typo = 1, items = { { 'text', 'a', 'extra' }, { 'columns', items = {
                { 'section', items = { { 'list', { { id = 'r1', label = 'Heal' }, 'plain' }, id = 'list', selected = 'r1', on_select = fn } } },
                { 'section', grow = 1, items = { { 'number', 'HP', id = 'n', value = 4, min = 1, max = 9, format = '%d%%' },
                  { 'choice', 'Side', id = 'c', options = { 'left', 'right' }, value = 'gone' }, { 'table', { 'A' }, { { 1, color = 'gold' } } },
                  { 'list', { " + Many(70, "'x'") + @" }, id = 'long' } } } } } } }");
            bool good = true;
            for (int i = 0; i < 3; i++) good &= _check.Check("w", spec, _unknown);
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 20; i++) good &= _check.Check("w", spec, _unknown);
                return AllocCounter.Since(before);
            });
            Assert.That(good, Is.True, _check.Error);
            Assert.That(_log.Count, Is.EqualTo(4), "typo, the text's third value, the pick that is gone and the cut rows, once each");
            Assert.That(bytes, Is.EqualTo(0));
        }

        // ---- the ask rule --------------------------------------------------------------------------------------------------
        // 6.1 rule 3, and the table worked through in the design: a row a test.

        [Test]
        public void TheFirstAskIsTaken()
        {
            var s = new ModUiAskState<bool>(false);
            Assert.That(s.Ask(true), Is.True, "what is drawn changed");
            Assert.That(s.Value, Is.True);
        }

        [Test]
        public void AFirstAskForWhatIsThereIsAnAskToo()
        {
            var s = new ModUiAskState<bool>(false);
            Assert.That(s.Ask(false), Is.False, "nothing to draw");
            s.Player(true);
            Assert.That(s.Ask(false), Is.False);
            Assert.That(s.Value, Is.True, "it was asked before the player's change, so it is the same ask");
        }

        [Test]
        public void TheSameAskLeavesThePlayersChange()
        {
            var s = new ModUiAskState<double>(0);
            s.Ask(50);
            Assert.That(s.Player(75), Is.True);
            for (int i = 0; i < 3; i++) Assert.That(s.Ask(50), Is.False);
            Assert.That(s.Value, Is.EqualTo(75));
        }

        [Test]
        public void ANewAskWinsOverThePlayer()
        {
            var s = new ModUiAskState<string>("");
            s.Ask("left");
            s.Player("right");
            Assert.That(s.Ask("middle"), Is.True);
            Assert.That(s.Value, Is.EqualTo("middle"));
            Assert.That(s.Ask("left"), Is.True, "and the old one, asked after it, is new again");
            Assert.That(s.Value, Is.EqualTo("left"));
        }

        [Test]
        public void ANewAskForWhatThePlayerChoseChangesNothingButIsRemembered()
        {
            var s = new ModUiAskState<bool>(false);
            s.Ask(false);
            s.Player(true); // on_change: the mod stores it, and its next spec says so
            Assert.That(s.Ask(true), Is.False);
            Assert.That(s.Value, Is.True);
            Assert.That(s.Ask(false), Is.True, "so the old value is a new ask now");
            Assert.That(s.Value, Is.False);
        }

        [Test]
        public void SetAlwaysWinsAndTheSameAskAfterItLeavesIt()
        {
            var s = new ModUiAskState<double>(0);
            s.Ask(50);
            s.Player(75);
            Assert.That(s.Set(20), Is.True);
            Assert.That(s.Value, Is.EqualTo(20));
            Assert.That(s.Ask(50), Is.False, "the spec's ask did not change");
            Assert.That(s.Value, Is.EqualTo(20));
            Assert.That(s.Set(20), Is.False, "set to what is there: nothing to draw");
            Assert.That(s.Ask(60), Is.True, "a new ask wins over a set, too");
            Assert.That(s.Value, Is.EqualTo(60));
        }

        [Test]
        public void SetToTheOldValueRefusesAnEditAndTheOldValueInASpecDoesNot()
        {
            var s = new ModUiAskState<string>("");
            s.Ask("a");
            s.Player("b");
            s.Ask("a");
            Assert.That(s.Value, Is.EqualTo("b"), "repeating the old value in a spec does nothing");
            Assert.That(s.Set("a"), Is.True);
            Assert.That(s.Value, Is.EqualTo("a"));
        }

        [Test]
        public void LeavingTheFieldOutKeepsWhatIsThere()
        {
            var s = new ModUiAskState<double>(7);
            Assert.That(s.Value, Is.EqualTo(7), "never asked: the kind's own");
            s.Player(9);
            Assert.That(s.Value, Is.EqualTo(9));
            // a spec without the field calls nothing. The ask before it is still the last one:
            s.Ask(1);
            s.Player(2);
            Assert.That(s.Ask(1), Is.False);
            Assert.That(s.Value, Is.EqualTo(2));
        }

        [Test]
        public void APlayersChangeToWhatIsThereIsNoChange()
        {
            var s = new ModUiAskState<bool>(false);
            Assert.That(s.Player(false), Is.False, "so no on_change runs");
            Assert.That(s.Player(true), Is.True);
        }

        [Test]
        public void AnItemLeftOutOfASpecStartsAgain()
        {
            var s = new ModUiAskState<bool>(false);
            s.Ask(false);
            s.Player(true);
            s = new ModUiAskState<bool>(false); // the host drops the state with the id
            s.Ask(false);
            Assert.That(s.Value, Is.False);
        }

        [Test]
        public void AskingAllocatesNothing()
        {
            var flag = new ModUiAskState<bool>(false);
            var number = new ModUiAskState<double>(0);
            var text = new ModUiAskState<string>("");
            int changes = 0;
            void Pass()
            {
                for (int i = 0; i < 100; i++)
                {
                    if (flag.Ask((i & 1) != 0) | number.Ask(i) | text.Ask((i & 1) != 0 ? "a" : "b")) changes++;
                    if (flag.Player((i & 2) != 0) | number.Set(3) | text.Set("c")) changes++;
                }
            }
            Pass();
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                Pass();
                return AllocCounter.Since(before);
            });
            Assert.That(changes, Is.GreaterThan(100));
            Assert.That(bytes, Is.EqualTo(0));
        }
    }
}
