#nullable enable

namespace FFXU.Runtime.Saves
{
    /// <summary>What a load does from where the game is (lane B148, load anywhere).</summary>
    internal enum LoadStep
    {
        /// <summary>Load now: free control, the title, or a scene the native load takes control from (codes 1, 7).</summary>
        Load,
        /// <summary>A battle runs: end it as an escape through the game's own end-of-battle path, then load (code 3).</summary>
        LeaveBattle,
        /// <summary>A map jump is queued or the title is not ready yet: wait a moment, then load (codes 5, 6).</summary>
        Wait,
        /// <summary>Unsafe or impossible: save screen, name entry, blitzball match, battle game over, or boot (codes 8-11, 2, 0).</summary>
        Refuse,
    }

    /// <summary>
    /// The route a load takes from each place (lane B148), from the native <c>ffxu_load_availability</c> code
    /// (<c>FfxGame.LoadAvailability</c>). No Unity types: testable.
    /// </summary>
    internal static class LoadRoute
    {
        internal static LoadStep Step(int loadAvailability) => loadAvailability switch
        {
            1 or 7 => LoadStep.Load,
            3 => LoadStep.LeaveBattle,
            5 or 6 => LoadStep.Wait,
            _ => LoadStep.Refuse,
        };

        /// <summary>Why a load is refused here (empty: it is not).</summary>
        internal static string Refusal(int loadAvailability) => Step(loadAvailability) != LoadStep.Refuse ? ""
            : loadAvailability switch
            {
                8 => "Not while the game's save screen is open",
                9 => "Not during name entry",
                10 => "Not during a blitzball match",
                11 => "Not during game over",
                _ => "Not available yet",
            };

        /// <summary>
        /// What the load leaves, for its prompt ("Leaves this battle"): empty where nothing is left (free control, the
        /// title). <paramref name="movie"/>: a movie is on screen; <paramref name="menu"/>: one of the game's menus is
        /// open (the field menu, a shop).
        /// </summary>
        /// <summary>The game's menu slot for the battle results (<c>MainMask</c> bit 0x20000, slot 0x11).</summary>
        internal const uint ResultsMask = 1u << 0x11;
        internal const int ConfirmScan = 0x1c, CancelScan = 0x2d;

        /// <summary>The key that closes the game's open menus a step at a time: the battle results (left after a
        /// battle ends) go on with Confirm, as a player closes them; every other menu backs out with Cancel.</summary>
        internal static int CloseKey(uint mainMask) => (mainMask & ResultsMask) != 0 ? ConfirmScan : CancelScan;

        internal static string Leaves(int loadAvailability, bool movie, bool menu) => loadAvailability switch
        {
            3 => "this battle",
            7 when movie => "this movie",
            7 when menu => "this menu",
            7 => "this cutscene",
            5 => "this scene",
            _ => "",
        };
    }

    /// <summary>
    /// One load waiting for its moment (lane B148): asks once for a battle to be left, waits out map changes, and fires
    /// once the game allows the load, or gives up with the reason. After a battle was left, the load waits until the
    /// game has allowed it for <see cref="SettleSeconds"/> (the field it returns to restarts its event first). A movie
    /// playing is skipped first (the game's own skip), as a load under it leaves the game's movie player running behind
    /// the loaded room (its picture over the field, the main menu held shut); the load fires once it has ended. The
    /// game's own main menu (Triangle) is closed the same way first: its load's map jump would wait behind the open menu.
    /// </summary>
    internal sealed class LoadWait
    {
        /// <summary>A battle still opening (its start message, its reads) takes no leave yet: asked again this often
        /// while it stays a battle; one already ending just reports so.</summary>
        internal const double SettleSeconds = 0.3, LimitSeconds = 30, LeaveAgainSeconds = 0.5;
        internal enum Act { None, Leave, SkipMovie, CloseMenu, Fire, Fail }
        private double _since = -1, _allowedSince = -1, _leftAt = -1;
        private int _lastCode = -1;
        internal bool Left { get; private set; }
        /// <summary>The caller logged its first leave (later asks are quiet).</summary>
        internal bool LeaveLogged { get; set; }
        /// <summary>A movie was playing when the load was allowed: it is skipped before the load.</summary>
        internal bool SkippedMovie { get; private set; }
        /// <summary>The game's main menu was open when the load was allowed: it is closed before the load.</summary>
        internal bool ClosedMenu { get; private set; }
        internal string Reason { get; private set; } = "";
        /// <summary>The place's code changed on the last tick (the caller logs the waits a load goes through).</summary>
        internal bool CodeChanged { get; set; }

        /// <param name="moviePlaying">A game movie is open (until the game closes its player).</param>
        /// <param name="menuOpen">The game's own main menu (Triangle) is open.</param>
        internal Act Tick(int code, double now, bool moviePlaying = false, bool menuOpen = false)
        {
            if (_since < 0) _since = now;
            if (code != _lastCode) { _lastCode = code; CodeChanged = true; }
            var act = Step(code, now, moviePlaying, menuOpen);
            if (act != LastAct) { LastAct = act; CodeChanged = true; }
            return act;
        }

        /// <summary>The act of the last tick (the caller logs each change).</summary>
        internal Act LastAct { get; private set; } = (Act)(-1);
        /// <summary>Seconds since the load was asked for.</summary>
        internal double Elapsed(double now) => _since < 0 ? 0 : now - _since;

        private Act Step(int code, double now, bool moviePlaying, bool menuOpen)
        {
            if (now - _since > LimitSeconds)
            {
                // what holds the load now, else what it went through
                Reason = code == 3 ? "The battle did not end, so nothing was loaded."
                    : moviePlaying ? "The movie did not end, so nothing was loaded."
                    : menuOpen ? "The game's menu did not close, so nothing was loaded."
                    : Left ? "The battle did not end, so nothing was loaded."
                    : SkippedMovie ? "The movie did not end, so nothing was loaded."
                    : ClosedMenu ? "The game's menu did not close, so nothing was loaded."
                    : "The game did not allow the load in time.";
                return Act.Fail;
            }
            var step = LoadRoute.Step(code);
            // between a battle's end and the field it returns to, the game briefly has no event: wait it out
            if (step == LoadStep.Refuse && Left && code != 8) step = LoadStep.Wait;
            switch (step)
            {
                case LoadStep.Load:
                    if (moviePlaying)
                    {
                        // asked again each frame until the game takes it (a skip waits for the movie's first frames)
                        SkippedMovie = true;
                        _allowedSince = -1;
                        return Act.SkipMovie;
                    }
                    if (menuOpen)
                    {
                        ClosedMenu = true;
                        _allowedSince = -1;
                        return Act.CloseMenu;
                    }
                    if (!Left && !SkippedMovie && !ClosedMenu) return Act.Fire;
                    if (_allowedSince < 0) _allowedSince = now;
                    return now - _allowedSince >= SettleSeconds ? Act.Fire : Act.None;
                case LoadStep.LeaveBattle:
                    _allowedSince = -1;
                    if (Left && now - _leftAt < LeaveAgainSeconds) return Act.None;
                    Left = true;
                    _leftAt = now;
                    return Act.Leave;
                case LoadStep.Wait:
                    _allowedSince = -1;
                    return Act.None;
                default:
                    Reason = SaveRules.Refusal("Loading", LoadRoute.Refusal(code));
                    return Act.Fail;
            }
        }
    }
}
