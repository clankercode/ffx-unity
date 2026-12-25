// FFXU (lane B449, auto-sale-marks): the auto-sale watch's place in the frame.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.EquipmentMarks
{
    /// <summary>
    /// Lane B449 (owner request 2026-12-16): runs <see cref="AutoSaleWatch"/> once a frame. While the setting is
    /// off or nothing is remembered it only asks whether the save is borrowed and allocates nothing; while it watches it reads one
    /// 64-bit stamp a frame and the 4,400-byte equipment table only after a change.
    /// </summary>
    public static class AutoSaleMarks
    {
        /// <summary>
        /// Frames the results gear exchange still counts after its state is left: the swap's write to the table and
        /// the state that leaves it can be seen one after the other.
        /// </summary>
        private const int ExchangeGrace = 8;

        private static readonly AutoSaleWatch Watch = new AutoSaleWatch(EquipmentMarksStore.Current);
        private static readonly byte[] Table = new byte[AutoSaleWatch.TableBytes];
        private static FfxGame? _game;
        private static int _epoch = int.MinValue;
        private static bool _armed;
        private static bool _reported;
        private static int _exchangeLeft;
        /// <summary>Whether the log already told of the table change the busy game made: once each time.</summary>
        private static bool _skipped;

        /// <summary>The watch (its state and counters), for tests and the debug view.</summary>
        public static AutoSaleWatch WatchState => Watch;

        /// <summary>Whether the native table watch is switched on for the current game.</summary>
        public static bool Armed => _armed;

        /// <summary>Whether gear like remembered gear is marked as it arrives: the setting, with something to go by.</summary>
        public static bool Effective =>
            UserSettings.Current.AutoMarkGear && EquipmentMarksStore.Current.RememberedCount > 0;

        /// <summary>What one frame is for the watch, read from the snapshot.</summary>
        public readonly struct Frame
        {
            /// <summary>The game stands still in a loaded save: tables may be compared.</summary>
            public readonly bool Quiet;
            /// <summary>A save or a load is under way: the game's save machine, or a load pressed for under its cover.</summary>
            public readonly bool Saving;
            /// <summary>The results gear exchange is on: gear was won with the inventory full.</summary>
            public readonly bool Exchange;

            public Frame(bool quiet, bool saving, bool exchange)
            {
                Quiet = quiet;
                Saving = saving;
                Exchange = exchange;
            }
        }

        /// <summary>The title screen: the equipment table still holds the last game's gear there.</summary>
        public static bool OnTitle(Snapshot s) => s.World.Map == PcMenuRouting.TitleMap && !s.World.MapChange;

        /// <summary>
        /// What the frame's <paramref name="snapshot"/> means for the watch. Not quiet: the title, a map or a scene
        /// still loading, a map jump under way, no valid save block, or a save or a load under way. A load is under
        /// way from the press to the loaded room being shown (the load cover), so a table it rewrites is never compared.
        /// </summary>
        public static Frame ReadFrame(Snapshot s)
        {
            bool saving = s.Menus.SaveState != 0 || LoadCover.Rule.Active;
            bool onTitle = OnTitle(s);
            bool quiet = !saving && !onTitle && s.Save.Valid
                && !s.World.MapLoading && !s.World.SceneLoading && !s.World.MapChange;
            var end = s.Menus.BattleEnd;
            return new Frame(quiet, saving, end.Open && end.GearFull && end.State >= 0x1c && end.State <= 0x29);
        }

        /// <summary>
        /// One frame. Called after the save controller's tick, whose load switches the save identity the watch goes
        /// by, with the frame's <paramref name="snapshot"/> (null: nothing to go by this frame).
        /// </summary>
        public static void Tick(FfxGame game, Snapshot? snapshot)
        {
            try
            {
                var store = EquipmentMarksStore.Current;
                // Lane B601: another player's gear is on the table. Counted down here whatever the setting says.
                bool held = snapshot != null ? store.StepHold(snapshot.Update) : store.Held;
                if (held || snapshot == null || !UserSettings.Current.AutoMarkGear || store.RememberedCount == 0)
                {
                    Disarm(game);
                    return;
                }

                // A new game, or another save's marks: the baseline starts again, so gear a load brought is not marked.
                if (!_armed || !ReferenceEquals(_game, game) || store.Epoch != _epoch)
                {
                    _game = game;
                    _epoch = store.Epoch;
                    Watch.Reset();
                    game.SetEquipmentWatch(true);
                    _armed = true;
                }

                var frame = ReadFrame(snapshot);
                if (frame.Exchange) _exchangeLeft = ExchangeGrace;
                else if (_exchangeLeft > 0) _exchangeLeft--;

                ulong stamp = game.EquipmentTableStamp();
                if (stamp == 0)
                {
                    // Nothing is kept yet: the game's first update since the watch came on has not run, or the game
                    // stopped (which switches the native watch off). Ask again.
                    game.SetEquipmentWatch(true);
                    return;
                }

                bool wasActive = Watch.State == AutoSaleState.Active;
                AutoSaleStep step = Watch.Step(stamp, frame.Quiet, frame.Saving);
                if (step == AutoSaleStep.Off)
                {
                    Disarm(game);
                    return;
                }
                if (step != AutoSaleStep.Changed)
                {
                    // A watching watch that waits again saw its table change while the game was busy (a load, a room
                    // change, a save): that table is never compared. Said once each time, for the log.
                    if (wasActive && !_skipped)
                    {
                        _skipped = true;
                        Debug.Log("ffx auto-sale: the equipment table changed while "
                            + (frame.Saving ? "a save or a load was under way" : "the game was not still")
                            + "; not compared, the next table is a new baseline");
                    }
                    return;
                }
                _skipped = false;

                stamp = game.EquipmentTable(Table);
                if (stamp == 0) return;
                int marked = Watch.Apply(Table, stamp, frame.Exchange || _exchangeLeft > 0);
                if (marked > 0)
                    Debug.Log("ffx auto-sale: " + marked + (marked == 1 ? " piece " : " pieces ") + "marked for sale: " + Watch.DescribeLast(Table));
            }
            catch (Exception e)
            {
                if (_reported) return;
                _reported = true;
                Debug.LogException(e);
            }
        }

        private static void Disarm(FfxGame game)
        {
            Watch.Reset();
            _exchangeLeft = 0;
            _skipped = false;
            if (!_armed) return;
            _armed = false;
            game.SetEquipmentWatch(false);
        }
    }
}
