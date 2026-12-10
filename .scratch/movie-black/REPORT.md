ready 4b7a4249

# B223 movie-black

**Cause** (owner logs, build 119). The game played the whole movie: 69 one-second lines of its own player lie
between `opened PRO_us.webm` and `closed PRO_us.webm (open 1; picture shown False)`. FFXU's picture never came; the
view closed with the game's movie: neither a view outliving the movie nor a stopped game. No stage is named: from the
open to the "plays at most at ×2" line MovieView logged nothing. Two stages stood unwatched: the stock file's import
(on the shared thread pool, no deadline) and the decoder's first frame ("prepared, frame -1"). Not reproduced (hidden
×1/×2 runs with the focus faked away).

**Fix** (`Runtime/Media/MovieView.cs`): a movie running without a picture is watched.
- `:450-474`: said at 3 s, then every 5 s, naming the stage;
- `:1003-1017`, `Interop/FfxGame.Content.cs:181`: a stock file not in after 4 s is asked for again on its own thread;
- a decoder without a first frame 3 s after its start is started again, twice;
- 10 s in (running wall seconds; a pause, a hold and a hidden window take none; `:702-760`) the movie is ended, as an
  undecodable one is.

Skip FMV would have got the owner out (proven on a picture-less view: closed 3.2 s after the open).

**Before/after** (import held 30 s, `--movie-import-delay=30 --movie-no-watch`): FAIL, "the view stood 15.0 s after
the open over it (... decoder frame -1; the game's movie playing True)". After: lines at 3, 4, 8 and 10 s ("ending the
movie"); PASS, "the view closed 10.0 s after the open with the movie ended (skip applied True)".

**Census** (hidden, final build): PRO_us at ×2 and ×1 and LCI_us (Luca, developer save 22) at ×2 and ×1, each with
the focus away from before the open (16 s) and at 3 s (8 s): 8/8 PASS, picture 0.04–0.06 s, every view closed with the
game's movie. Not run: a real focus loss, sound, a third movie.

**Checks**: EditMode `Movie|CutsceneSkip|SkipFmv|Focus|NoPicture` 204/204 (15 new); `tools/unity.sh check` compile
ok; `tools/xleft.sh sweep 7 15 27` 3/3 PASS, 3 exact (native untouched). Runs: `.scratch/movie-black/evidence.txt`.

**Owner check**: Great Hall from Q-68, talk to everyone once: the Seymour movie shows its picture, or ends by itself
within 10 s with the game going on (a `ffx: movies: PRO_us.webm:` Player.log line names the stage). Skip FMV works on
a black movie. Alt-tab away and back during a movie.
