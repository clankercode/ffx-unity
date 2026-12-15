using System.Collections.Generic;
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class SaveLoadView
    {
        private readonly VisualElement _dim, _box, _dialog;
        private readonly Label _help, _count, _message;
        private readonly MenuList _list, _buttons;
        private readonly List<string> _rows = new();
        private readonly string[] _answers = new string[2];
        private int _version = -1, _top, _askedLoad = -1, _classicLoadSlot = -1;
        private bool _open, _sawClassicLoadConfirm;
        private uint _state;

        internal SaveLoadView(VisualElement root, Ui ui)
        {
            _dim = new VisualElement { name = "save-load", pickingMode = PickingMode.Ignore };
            _dim.AddToClassList("ui-dimmer"); root.Add(_dim);
            var area = SafeArea.Create(_dim, SafeAreaRole.Menu); // lane B11 / B84
            _box = Ui.Panel(area, "save-files", 1040); Ui.Center(_box);
            _help = Ui.Label(_box, "ui-title"); _count = Ui.Label(_box);
            _list = ui.Menu(_box, "slots");
            _list.GameMenuOpen = () => _open && MachineShowsScreen(_state);
            _dialog = Ui.Panel(area, "save-confirmation", 500); Ui.Center(_dialog);
            _dialog.style.top = Length.Percent(40);
            _message = Ui.Label(_dialog); _buttons = ui.Menu(_dialog, "save-buttons", true);
            _buttons.GameMenuOpen = _list.GameMenuOpen;
            Ui.Show(_dim, false);
        }

        /// <summary>
        /// Whether the game's save machine (<c>g_SaveMachineState</c>, <c>0x00ce72e8</c>) is in a state that has a
        /// screen: 1..6 (save), 0xb..0x11 (load) and 0x15..0x1b (the Al Bhed compilation sphere's merge into a save),
        /// the states <c>SaveDataMachine_Update</c> runs a handler for (ffx-rust <c>ffx-system/src/m5a_savedata.rs</c>,
        /// <c>machine_update</c>). 0 and 0xa are idle, and 0x14 is where the sphere's merge ends (<c>save_done</c>): no
        /// handler, no screen. Treating 0x14 as open kept the list up after the sphere, its rows still sending the game
        /// Up and Down (lane B29).
        /// </summary>
        internal static bool MachineShowsScreen(uint saveState) =>
            saveState is >= 1 and <= 6 or >= 0xb and <= 0x11 or >= 0x15 and <= 0x1b;

        /// <summary>The compilation sphere's own screens: the save machine picking the save to merge (0x15..0x17), merging
        /// it (0x18) and listing the primers after it (0x19..0x1b). The game's own list stops at slot 199 (lane B365).</summary>
        internal static bool CompilationSphere(uint saveState) => saveState is >= 0x15 and <= 0x1b;

        /// <summary>True while the compilation sphere's screen is drawn (lane B365: mod API 18 windows for that screen).</summary>
        internal static bool CompilationSphereOpen(uint saveState, FlashScreens flash) =>
            CompilationSphere(saveState) && flash != null && flash.Shown > 0;

        /// <summary>Loading (0xb..0x11) confirms on the first button (Yes / Load). Saving keeps the game's button.</summary>
        internal static int ConfirmCursor(uint saveState, int gameButton) =>
            saveState is >= 0xb and <= 0x11 ? 0 : gameButton;

        internal void Render(Snapshot s, FlashScreens flash)
        {
            uint st = s.Menus.SaveState;
            bool inLoad = st is >= 0xb and <= 0x11;
            if (inLoad)
            {
                int listIndex = flash.Focus >= 0 ? flash.Focus : (s.Menus.SaveCursor >= 0 ? s.Menus.SaveTop + s.Menus.SaveCursor : -1);
                if (listIndex >= 0)
                {
                    _classicLoadSlot = flash.Items.TryGetValue(listIndex, out var item) && item.SlotNumber >= 0
                        ? item.SlotNumber
                        : listIndex;
                }
                // 0x0d is the Yes/No prompt (may be cancelled back to 0x0c); 0x0e/0x0f run only after Yes; 0x10 is CRC/rename error.
                if (st is 0xe or 0xf) _sawClassicLoadConfirm = true;
                else if (st is 0xc or 0x10) _sawClassicLoadConfirm = false;
            }
            else if (_sawClassicLoadConfirm)
            {
                _sawClassicLoadConfirm = false;
                if (_classicLoadSlot >= 0)
                {
                    bool classic = !(GameHost.Instance?.Game?.AnywhereActive ?? false);
                    EquipmentMarks.EquipmentMarksStore.Current.SetSaveIdentity(
                        EquipmentMarks.EquipmentMarksStore.SaveKeyForSlot(classic, _classicLoadSlot), forceReload: true);
                }
            }
            bool open = MachineShowsScreen(st) && flash.Shown > 0;
            _state = st;
            Ui.Show(_dim, open);
            bool wasOpen = _open; _open = open;
            if (!open || wasOpen && _version == flash.Version && _top == s.Menus.SaveTop) return;
            _version = flash.Version; _top = s.Menus.SaveTop;
            Ui.Text(_help, MessageView.Clean(flash.Help)); Ui.Text(_count, flash.Count);
            _rows.Clear(); int cursor = -1;
            foreach (var row in flash.Items)
            {
                if (row.Key < _top || row.Key >= _top + 5) continue;
                if (row.Key == flash.Focus) cursor = _rows.Count;
                _rows.Add(row.Value.Text);
            }
            _list.Present(_rows, flash.Question.HasValue || flash.Message != null ? -1 : cursor, _top);
            bool modal = flash.Question.HasValue || flash.Message != null;
            Ui.Show(_dialog, modal);
            if (!modal) return;
            Ui.Show(_buttons.Root, flash.Question.HasValue);
            if (flash.Question is { } q)
            {
                Ui.Text(_message, MessageView.Clean(q.Text.Replace("@el@", "\n")));
                _answers[0] = q.Yes; _answers[1] = q.No;
                // A load confirmation starts on Yes (Load). Ask the game to move there; the mark follows its cursor,
                // so Confirm still does what the game has selected. Esc and B stay the game's cancel.
                _buttons.Present(_answers, flash.Button, flash.QuestionSeq);
                // Once per question, not once per save screen: Shown only rises when the screen opens.
                // Mark it even when the game already has Yes, so a later Right is not pulled back.
                int want = ConfirmCursor(s.Menus.SaveState, flash.Button);
                if (_askedLoad != flash.QuestionSeq)
                {
                    _askedLoad = flash.QuestionSeq;
                    if (want != flash.Button) _buttons.Select(want, false);
                }
            }
            else Ui.Text(_message, MessageView.Clean(flash.Message.Replace("@el@", "\n")));
        }
    }
}
