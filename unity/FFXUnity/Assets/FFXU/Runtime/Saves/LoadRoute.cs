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
        /// <summary>Valid developer save numbers in <c>FFX_Data.vbf</c> (<c>ffx_host::devsave::LAST</c>).</summary>
        internal const int MinDevSave = 1, MaxDevSave = 110;
        internal static bool ValidDevSave(int n) => n >= MinDevSave && n <= MaxDevSave;

        /// <summary>Whether a native load refusal reflects a transient state change that raced with C#'s check (e.g.
        /// a post-battle map jump or wave 2 of a multi-part battle) and should be retried instead of aborting.</summary>
        internal static bool IsTransientLoadError(int loadAvailability, string message) =>
            Step(loadAvailability) is LoadStep.LeaveBattle or LoadStep.Wait
            || loadAvailability is 0 or 2
            || message.StartsWith("Not in battle", System.StringComparison.Ordinal)
            || message.StartsWith("Not while the map is changing", System.StringComparison.Ordinal)
            || message.StartsWith("The title screen is not ready", System.StringComparison.Ordinal)
            || message.StartsWith("The game has not started", System.StringComparison.Ordinal);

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
        /// <summary>Lane B434: a battle that stays busy this long after its first leave (a command that never ends:
        /// the owner's Evrae summon) is ended at once, the game's own soft-reset end back to the field
        /// (<see cref="Act.ForceEnd"/>, asked again at <see cref="LeaveAgainSeconds"/>); a working leave ends a battle
        /// within a second or two. <see cref="NoteSeconds"/>: how long a load waits before the loading screen says on
        /// what (and that Cancel stays).</summary>
        internal const double ForceEndSeconds = 3, NoteSeconds = 1;
        /// <summary>Lane B434 review: how long a Cancel pressed after a leave waits for a leave or forced end already
        /// on its way to the frame boundary (each lands within a frame) before it drops the load.</summary>
        internal const double CancelSettleSeconds = 0.5;
        internal enum Act { None, Leave, SkipMovie, CloseMenu, CloseSaveScreen, Fire, Fail, ForceEnd, Cancelled }
        /// <summary>Lane B434 review: what a Cancel press does (<see cref="AskCancel"/>).</summary>
        internal enum CancelAnswer { Drop, Pending, Refused }
        /// <summary>Lane B434: what the load waits on, for the loading screen ("" while it has not waited
        /// <see cref="NoteSeconds"/>).</summary>
        internal string Note { get; private set; } = "";
        /// <summary>The loading screen's title line for <paramref name="note"/>.</summary>
        /// <param name="canCancel">Cancel can still stay (<see cref="CanCancel"/>): said only then.</param>
        internal static string ScreenTitle(string note, bool canCancel = true) =>
            note.Length == 0 ? "Preparing the next area…" : canCancel ? note + "  Cancel: stay here" : note;
        /// <summary>Lane B434 review: a leave or forced end this load asked for took (the battle left its running
        /// step after running since the leave, or the place is no longer a battle): from then on the battle is gone
        /// whatever the player presses, so Cancel can no longer stay in it; the load goes on instead of leaving the
        /// player in the field past the battle.</summary>
        internal bool EndUnderway { get; private set; }
        /// <summary>Lane B434 review: Cancel would still leave the player where they were.</summary>
        internal bool CanCancel => !EndUnderway;
        /// <summary>Lane B434 review: a Cancel was pressed but the battle's end had already been set going.</summary>
        internal bool CancelRefused { get; private set; }
        private double _cancelAt = -1;
        private bool _seenActive;

        /// <summary>Lane B434 review: the player pressed Cancel. Before anything was asked of a battle the load is
        /// dropped at once; after a leave or forced end was asked, nothing more is asked and the load is dropped
        /// (<see cref="Act.Cancelled"/>) once <see cref="CancelSettleSeconds"/> show the battle still running as it
        /// was; refused when its end is under way.</summary>
        internal CancelAnswer AskCancel(double now)
        {
            if (EndUnderway) { CancelRefused = true; return CancelAnswer.Refused; }
            if (!Left && !Forced) return CancelAnswer.Drop;
            if (_cancelAt < 0) _cancelAt = now;
            return CancelAnswer.Pending;
        }
        /// <summary>Lane B434: the battle stayed busy past <see cref="ForceEndSeconds"/> and its end was forced.</summary>
        internal bool Forced { get; private set; }
        private double _since = -1, _allowedSince = -1, _leftAt = -1, _firstLeftAt = -1, _forcedAt = -1;
        private int _lastCode = -1;
        internal bool Left { get; private set; }
        /// <summary>The caller logged its first leave (later asks are quiet).</summary>
        internal bool LeaveLogged { get; set; }
        /// <summary>Lane B434: the caller logged its first forced end.</summary>
        internal bool ForceLogged { get; set; }
        /// <summary>A movie was playing when the load was allowed: it is skipped before the load.</summary>
        internal bool SkippedMovie { get; private set; }
        /// <summary>The game's main menu was open when the load was allowed: it is closed before the load.</summary>
        internal bool ClosedMenu { get; private set; }
        internal string Reason { get; private set; } = "";
        /// <summary>The place's code changed on the last tick (the caller logs the waits a load goes through).</summary>
        internal bool CodeChanged { get; set; }

        /// <param name="moviePlaying">A game movie is open (until the game closes its player).</param>
        /// <param name="menuOpen">The game's own main menu (Triangle) is open.</param>
        /// <param name="battleActive">Lane B434 review: the battle runs (its status 1; true when unknown).</param>
        internal Act Tick(int code, double now, bool moviePlaying = false, bool menuOpen = false, bool battleActive = true)
        {
            if (_since < 0) _since = now;
            if (code != _lastCode) { _lastCode = code; CodeChanged = true; }
            // a battle still opening (not yet running) is not "ending": only one seen running that stops is
            if (code == 3 && battleActive) _seenActive = true;
            if (Left && !EndUnderway && (code != 3 || (_seenActive && !battleActive))) EndUnderway = true;
            if (_cancelAt >= 0 && EndUnderway) { _cancelAt = -1; CancelRefused = true; }
            var act = _cancelAt >= 0
                ? (now - _cancelAt >= CancelSettleSeconds ? Act.Cancelled : Act.None)
                : Step(code, now, moviePlaying, menuOpen);
            if (act != LastAct) { LastAct = act; CodeChanged = true; }
            Note = now - _since < NoteSeconds ? "" : NoteFor(code, moviePlaying, menuOpen);
            return act;
        }

        /// <summary>The act of the last tick (the caller logs each change).</summary>
        internal Act LastAct { get; private set; } = (Act)(-1);
        /// <summary>Seconds since the load was asked for.</summary>
        internal double Elapsed(double now) => _since < 0 ? 0 : now - _since;

        private Act Step(int code, double now, bool moviePlaying, bool menuOpen)
        {
            var step = LoadRoute.Step(code);
            if (now - _since > LimitSeconds)
            {
                // If a battle was already left and the game is now loadable (1 or 7), fire the load rather than
                // abandoning the player in the field with the battle skipped.
                if (Left && step == LoadStep.Load) return Act.Fire;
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
            // If a post-battle cutscene opened the game's save screen after we left a battle, close it so the load
            // still runs instead of leaving the player past the battle.
            if (Left && code == 8)
            {
                _allowedSince = -1;
                return Act.CloseSaveScreen;
            }
            // between a battle's end and the field it returns to, the game briefly has no event: wait it out
            if (Left && code is 0 or 2) step = LoadStep.Wait;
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
                    if (Left && now - _firstLeftAt >= ForceEndSeconds)
                    {
                        // lane B434: still a battle past the bound (a command that never ends): its end is forced
                        if (_forcedAt >= 0 && now - _forcedAt < LeaveAgainSeconds) return Act.None;
                        Forced = true;
                        _forcedAt = now;
                        return Act.ForceEnd;
                    }
                    if (Left && now - _leftAt < LeaveAgainSeconds) return Act.None;
                    if (!Left) _firstLeftAt = now;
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

        private string NoteFor(int code, bool moviePlaying, bool menuOpen)
        {
            if (code == 3) return EndUnderway ? "The battle is ending…"
                : Forced ? "The battle is stuck: ending it…" : "Waiting for the battle to end…";
            if (moviePlaying) return "Waiting for the movie to close…";
            if (menuOpen) return "Waiting for the game's menu to close…";
            return code switch
            {
                5 => "Waiting for the map change…",
                6 => "Waiting for the start screen…",
                8 => "Waiting for the game's save screen to close…",
                0 or 2 when Left => "Waiting for the battle to end…",
                _ => "",
            };
        }
    }
}
