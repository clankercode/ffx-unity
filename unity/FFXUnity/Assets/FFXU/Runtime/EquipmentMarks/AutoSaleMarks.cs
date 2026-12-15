// FFXU (lane B449, auto-sale-marks): the auto-sale watch's place in the frame.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.EquipmentMarks
{
    /// <summary>
    /// Lane B449 (owner request 2026-12-16): runs <see cref="AutoSaleWatch"/> once a frame. While the setting is
    /// off or nothing is remembered it makes no native call and allocates nothing; while it watches it reads one
    /// 64-bit stamp a frame and the 4,400-byte equipment table only after a change.
    /// </summary>
    public static class AutoSaleMarks
    {
        private static readonly AutoSaleWatch Watch = new AutoSaleWatch(EquipmentMarksStore.Current);
        private static readonly byte[] Table = new byte[AutoSaleWatch.TableBytes];
        private static FfxGame? _game;
        private static int _epoch = int.MinValue;
        private static bool _armed;
        private static bool _reported;

        /// <summary>The watch (its state and counters), for tests and the debug view.</summary>
        public static AutoSaleWatch WatchState => Watch;

        /// <summary>Whether the native table watch is switched on for the current game.</summary>
        public static bool Armed => _armed;

        /// <summary>Whether gear like remembered gear is marked as it arrives: the setting, with something to go by.</summary>
        public static bool Effective =>
            UserSettings.Current.AutoMarkGear && EquipmentMarksStore.Current.RememberedCount > 0;

        /// <summary>
        /// One frame. Called after the save controller's tick, whose load switches the save identity the watch goes
        /// by, with the frame's <paramref name="snapshot"/> (null: nothing to go by this frame).
        /// </summary>
        public static void Tick(FfxGame game, Snapshot? snapshot)
        {
            try
            {
                var store = EquipmentMarksStore.Current;
                if (snapshot == null || !UserSettings.Current.AutoMarkGear || store.RememberedCount == 0)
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

                bool saving = snapshot.Menus.SaveState != 0;
                bool onTitle = snapshot.World.Map == PcMenuRouting.TitleMap && !snapshot.World.MapChange;
                bool quiet = !saving && !onTitle && snapshot.Save.Valid
                    && !snapshot.World.MapLoading && !snapshot.World.SceneLoading && !snapshot.World.MapChange;

                ulong stamp = game.EquipmentTableStamp();
                if (stamp == 0)
                {
                    // Nothing is kept yet: the game's first update since the watch came on has not run, or the game
                    // stopped (which switches the native watch off). Ask again.
                    game.SetEquipmentWatch(true);
                    return;
                }

                AutoSaleStep step = Watch.Step(stamp, quiet, saving);
                if (step == AutoSaleStep.Off)
                {
                    Disarm(game);
                    return;
                }
                if (step != AutoSaleStep.Changed) return;

                stamp = game.EquipmentTable(Table);
                if (stamp == 0) return;
                int marked = Watch.Apply(Table, stamp);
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
            if (!_armed) return;
            _armed = false;
            game.SetEquipmentWatch(false);
        }
    }
}
