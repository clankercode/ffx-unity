# Things for the owner to try

The owner works through this list in one sitting (asked 2026-12-05). Every item is something to try in a progress
build, and only the owner can do it: it needs their own saves, their eyes or a full play-through. The status
report's "Unblock Me" gives only the count of open items here.

**How to keep this list**
- Add an item when a build's README asks the owner to try something, or when a lane can't check something itself.
- Each item names its build (or the files to look at or listen to), says exactly what to do and what to look for, and
  has a `Result:` line.
- When the owner reports back, write the result in. A pass moves the item to "Done". A fail goes in as a new
  BACKLOG item, linked from here.
- Questions and choices go to the owner in "Unblock Me", not here.

The newest build is in `/data/progress/ffxu/` (run its `ffx.sh`).

## Open

1. **Opening movie at ×2** (from build 028). Start a new game with "Skip intro" off, set the speed to ×2, and watch
   the opening movie through. Look for the picture and voice staying together, and your speed coming back after it.
   It has never been run end to end: no developer save reaches it.
   Result:
2. **Klikk's cutscene, your save 19** (from build 028). Play through the Klikk fight. In the cutscene after it,
   check that Klikk is the right size, the Al Bhed hold rifles, and Rikku takes her goggles off. That cutscene
   hasn't been seen yet; the goggles were checked on a developer save.
   Result:
3. **Movies at ×4 or ×8** (from build 028). Play into any movie at ×4 or ×8. It should play at ×2, and your speed
   should come back after it.
   Result:
4. **Cutscene skip** (from build 029). In any in-engine cutscene, press Ctrl+Shift+Right. It should fast-forward
   to where you have control. At a question with choices it must stop and pick nothing. Esc or a second
   Ctrl+Shift+Right stops it. Stopping at a choice is covered by tests and a review, not by a live run.
   Result:
5. **Map 20's ground, your save 27** (from build 029, fixed since 028). Load save 27 and look at the middle of the
   T intersection on map 20 (Besaid). There should be no square holes in the ground.
   Result:
6. **The cloister doors** (from build 017-020 reports). In the Cloister of Trials at Besaid, watch the doors as
   Tidus runs through. In current builds they swing open before he reaches them. If you still see a wall, note the
   camera angle and the moment it shows. (BACKLOG "Waiting for the owner to recheck".)
   Result:
7. **Battle-entry glass and the flashback filter** (landed 19c3808; in the first build after 029). Start any
   battle from the field in each look (Classic and Remastered): the screen should crack into glass pieces showing
   the field, which fall away to the battle. Then play into a flashback, such as Tidus's memories in Baaj or the
   ones told at the campfire: the game's sepia, grain and vignette should cover the whole picture. The flashback
   was checked only with an edited stand-in save, never on your own path.
   Result:
8. **Naming screens** (landed fed2676; in the first build after 030). FFXU now draws the game's naming screen
   itself. Try it when the game asks for a name: Tidus at the start, and an aeon when you first get one (Valefor
   after Besaid's Cloister). Type with the keyboard, then with a pad: the name should be kept in your save, and Esc
   or Default gives the game's name. Naming an aeon hasn't been run live, because no developer save reaches one
   without a Cloister or a boss. Tidus and the airship password were checked in English, Japanese, Korean and
   Chinese.
   Result:
9. **Listen: which time-stretch for sped-up sound effects** (lane audio-buses, 2026-12-05). These are WAV files, not
   a build: `.scratch/owner-listen/b24-stretch/` in the repository folder. Compare `effects-2-wsola.wav` (what FFXU
   uses) with `effects-2-ss1440.wav` (Signalsmith Stretch), and the same at 1.5. Signalsmith keeps more of the
   effects' crispness (high frequencies), but it adds 22-25 ms of delay and costs 3-5x the CPU. So FFXU keeps WSOLA
   unless you hear a clear difference. The `dialogue-*`, `music-*`, `chord-*` and `tone-*` files are the same
   comparison for the other sounds. The `-source` files are the originals at 1x.
   Result:
10. **Listen: music and ambience at normal speed while the game runs faster** (landed 8535d01; in the first build
    after 031). WAV files: `.scratch/owner-listen/b24-buses/` (its README.txt lists them). Compare `*-whole` (the old
    way: the whole mix sped up) with `*-buses` (the new way: music and the sea play at 1×, voices and effects follow
    the game) at ×1.5 and ×2. Is the music steadier, and is any voice or effect worse? In a build, Settings › Audio has
    "Music speed" and "Ambience speed" (Normal by default, or Game speed); try a battle at ×2 with each.
    Result:
11. **The operations menu and camera modes** (landed 37280ec; in the first build after 031). Tap `\` twice to open
    the menu. Try Free (the game holds; WASD or the left stick fly, the mouse or right stick look), Third person and
    First person (walk as usual; the view follows), and the Speed, Pause, Step, Save now and Load rows. Also check, as
    no run has yet: a `\` typed on a naming screen types; a double `\` over the Esc menu does nothing; Load refuses
    while the game is paused or in Free; with F12 open in Free, WASD doesn't move the camera. In Third person, orbit
    with the mouse beside the bushes at Besaid's beach entrance: the camera should stop in front of the leaves and
    rock, never inside them (532af16).
    Result:
12. **The new pyreflies (Smoke)** (landed 6922937; in the first build after 032). Settings › Graphics › "Pyreflies" is
    Smoke by default, or Classic. It needs the Remastered look; under `--look=classic` the row reads "Classic (this
    run)". Kill fiends near the camera and far from it; devsave 7's underwater fight is the one in the pyreflies
    gallery (status page › fx/pyreflies). Look for:
    - a soft flash at the body, with no hard ring;
    - about a dozen lights leaving unevenly, in twos and threes, each trailing iridescent smoke with fine laser-thin
      threads (blue, violet, rose and gold, never grey) that swirls, rises and lingers, with the last two lights
      drifting up alone;
    - smooth motion at ×1, ×2 and ×4, and with the fps cap off;
    - a pause mid-burst holds it still;
    - flipping the setting mid-fight removes what's showing at once, and the next kill uses the new choice.
    Known: at the fight's farthest camera the lights are small points, though each keeps its trail. Is it beautiful
    and mysterious enough? Is anything too bright, too busy or too faint?
    Result:
13. **Smooth picture at game speed** (landed 53bca66; in the first build after 033). Start a battle with plenty of
    effects (spells, summons, Overdrives) and switch to ×2, then ×4. Look for:
    - effects (magic, flames, sparkles) that move smoothly instead of jumping a step every few frames;
    - people and the camera moving without jerks, while a real camera cut still cuts rather than swinging across;
    - at ×1, the picture exactly as before (nothing is blended at ×1).
    Known: at ×4 a few effect texture frames still go missing, because the game folds several of its frames into one
    update (lane N3 is on it), and Kilika's woods (developer save 15) stays slow at speed for the same reason.
    Before/after clip: `.scratch/landed/game-frames/clips/battle-x4-gpu-before-after.mp4`.
    **Question:** which of your saves shows the underwater scene with the fish-men in Baaj Temple? Developer save 1
    starts above the water (bjyt02), and the lane couldn't reach the scene from there. A save just before it lets us
    check its texture animations at speed.
    Answer (owner, 2026-12-05): save 30; walk forward a bit from where it loads. A lane can check it with a read-only
    copy (see BACKLOG).
    Result:
14. **Smoother, faster fields** (landed 5b8fe74; in the first build after 033). FFXU no longer runs the game's own
    hidden 3D draw, whose picture it never showed, so the game reaches full speed where it used to slow down.
    - Kilika's woods (developer save 15), walking at ×1: full speed now (it ran about 30% slow before). Tidus, his
      hair and clothes, and people's faces should move as before, with nothing frozen or stiff.
    - Besaid (save 7) and a battle there at ×1: attacks, damage numbers and the Overkill burst as before; the frame-time
      graph (`-`) well under 33 ms.
    - Baaj (save 1): faster than before, not yet full speed (heavy effects).
    - If anything looks wrong, compare with `--game-world-render` (the game's hidden draw back on) and say what
      differs. `--skip-vfx-draw` is an off-by-default experiment that brings Baaj to full speed; it isn't proven exact
      in battles with spells yet.
    Result:
15. **Spiral Cut and the other Overdrive screens** (landed 13a6d0e; in build 035). Your report that Spiral Cut did
    nothing came from 033/034, which didn't have these screens. Fill Tidus's Overdrive gauge and use Spiral Cut: the
    timing bar should show with its bright zone and moving marker, and Confirm (C or Enter) with the marker in the
    zone should land the hit. If your save has Auron or Lulu with a full gauge, try Bushido (press the buttons shown,
    in order) and Fury (Left and Right in turn). Checked on x-left with developer saves 7 and 12, never on your path.
    Result:
16. **The mouse's back button** (landed 23e6776; in build 035). Press it in the Esc menu, Settings, the save list,
    the operations menu, the room map and the game's own menu (V) and its sub-screens. Each press should go back one
    level, as X or Esc does. In battle it does nothing yet.
    Result:
17. **Third person with WASD and past the floor's edge** (landed 22be01b; in build 035). Operations menu › Camera ›
    Mode: Third person, then walk with WASD (the arrow keys still work). With the game's camera WASD should do
    nothing. On a narrow path (Besaid's beach path) the camera should now reach its full distance. If it swings out
    somewhere it looks wrong, turn on Camera › "Boom stops at the floor's edge" and say where.
    Result:
18. **The game's message windows fade, and the new-game choices** (landed f5616b7; in the first build after 035).
    Start a New Game: the "sphere grid" and "music" choice windows should fade in and out smoothly instead of
    stepping. Press Esc while a choice is up: its window dims with the world and stays where it is.
    Result:
19. **The Al Bhed compilation sphere's save menu** (landed f5616b7; your build-020 report). At any Al Bhed
    compilation sphere, merge it into a save. The save menu should close when it's done, and moving the mouse where
    it was shouldn't walk Tidus.
    Result:
20. **Al Bhed after Klikk** (landed f5616b7; your build-020 report). After the Klikk fight (your save 32 is just
    before it), Rikku's lines should be in Al Bhed, with the letters you've found shown in English. Checked by native
    tests against the game's own conversion; never run live on your path.
    Result:
21. **Key prompts name your key** (landed f5616b7; your build-020 report). New Game: the opening's tutorial window
    "Go down." should show the key before the colon (for example "[↓]"). With a pad, after pressing a button on it,
    it shows the pad's button instead. The live window couldn't be reached by a check in time; the check drew the
    same line in its own window.
    Result:
22. **Battle UI fixes from your list** (landed f1ad255; in the first build after 035).
    - Klikk's turn-order picture (your save 32): its backdrop is now a dark teal, turned away from Klikk's own colours,
      instead of purple on purple. Other fiends get their own contrasting colour. Each fiend now also has a thin light
      outline inside its icon (landed with the build after 035, d96eaa0).
    - Greyed-out commands: with the cursor or the mouse on one, its highlight is grey (no gold edge, warm text or gold
      arrow).
    - A whole-side target (an item on all allies, or Grenade on all enemies): click any marker, any battler's row or
      the "All enemies"/"All allies" heading to confirm. Grenade itself wasn't reachable by the check; try it.
    - Auron's Bushido shows your keys (for example ↓←↑→ S D X C) or your pad's buttons.
    Result:
23. **Klikk's subtitle when Rikku arrives** (landed 2cca0e7; in the first build after 035). Your save 32: in the
    Klikk fight, when Rikku arrives, the window should show her line ("Gimme a break!!!"), not Tidus's earlier "Just
    hold on. I'll get more wood!". Checked live on save 32 up to the grenade tutorial.
    Result:
24. **Weapon and armour names in battle** (landed 1bc0fa9; in build 037). In a battle, open the
    Weapon and Armor lists (Right on the command menu, to the page with Weapon/Armor/Escape). Each row should name the
    piece ("Longsword", "Metal Shield"), never `0x5000` or a blank. Checked on developer save 51 in both looks.
    Result:
25. **The operations menu's X, and pauses that don't undo each other** (landed with ops-close; in build
    037). Open the operations menu (`\` twice): an X at its top right closes it with a click, and the click
    doesn't reach the game. Then: set Camera › Mode to Free (the game holds), open F12, press "Pause updates", then
    "Resume updates": the game should stay held (F12 says who still holds it) until you leave Free. The same with the
    room map (M) opened and closed while Free holds. No run clicked the X with a real mouse yet.
    Result:
26. **The blur behind the game's own menu** (landed 95d94bd; in build 038). Press V in the field:
    the world behind the game's menu should blur under glass, as it does behind the Esc menu, with the game's windows
    and text still sharp. Try Items, Abilities, Config and Help; then Esc over the open game menu (only one blur,
    no flash when it closes back); then Settings › Menu background set to Blur and Dim. The sphere grid board, shops,
    name entry and save screens keep the plain look. The very first V press may stutter once (the glass is made
    then). Checked on developer save 7 headless; the game's own save and load menus weren't reached.
    Result:
27. **Tabs over the battle command window** (landed 2531590; in build 038). In any battle, three
    short tabs sit on the command window's top edge: "◂ Overdrive/Trigger", "Commands", "Equip ▸". The lit one follows
    the game's own page (Left and Right on the d-pad), and the Weapon list under Equip keeps Equip lit. Click a tab
    to switch where one press would (from Commands to either side, or back); the far side and deeper lists do nothing.
    The Overdrive tab turns gold when an Overdrive is ready. Both looks. Checked by a self-check clicking all 5 moves
    on Tidus's turn; not yet by hand with a real mouse.
    Result:
28. **Skipping a Cloister of Trials** (landed e130387; in build 038). Your save
    `ffx_008-in-cloister` (Besaid's cloister, unfinished): about half a second after you have control, a panel
    "Cloister of Trials" offers "Skip it + Destruction Sphere", "Skip it" and "Play it myself". Try each from a fresh
    load: the first ends in the next room with the Rod of Wisdom in your items; the second ends there with the
    hidden chest still closed; the third closes the panel and changes nothing. Esc or the mouse's back button
    dismisses it like the third; the game doesn't pause meanwhile. Settings › Game › "Cloister of Trials" set to Off
    stops the offer. Checked live at Besaid only (all three choices); the other five cloisters need a save inside
    them. The "Prize taken" line may name the item in Japanese (BACKLOG, UI polish).
    Result:
29. **Background volume** (your report; landed def3493; in build 038). Settings › Audio: set
    Background well below Master, then click another window while the game plays: the game's sound (music, voices,
    effects) should drop to Background × Master within about a tenth of a second, and come back when you click the
    game again. Try it during a movie too, and with Mute Background. Measured on the test box with your levels
    (Master 0.406, Background 0.135): the game's mix 0.406 focused, 0.055 unfocused. Not yet listened to by ear, and
    no real movie was measured (a test tone stood in).
    Result:
30. **People and props stay put in Third person, First person and Free** (your report; landed 40a0d01; in the
    first build after 038). Besaid village (developer save 8, or walk there): in Third person, turn the camera away
    from where the game's own camera looks, and walk past the tents and the villagers. Nobody should pop in or out
    while they're in view; the shopkeeper and the NPCs at the back of the tent now show. The same in Free, flying
    round. With the game's camera nothing changes. Known: a villager the game's camera can't see has its hair and
    cloth hanging still (not swaying) until the game's camera sees them again (BACKLOG).
    Result:
31. **Battle targets outlined, and bodies picked with the mouse** (your request; landed 5c23cd7; in the first build
    after 039). In any battle (developer save 7 has Besaid's), choose Attack: the fiend the game aims at gets a soft
    warm ring; choose a Potion: your party member gets a cool ring. Move the mouse over a fiend's or a party member's
    body: the game's own cursor walks to it; click: that target is confirmed. Check that a still mouse never moves
    the cursor while you use the keyboard or a pad, and that a key press stops a walk that's under way. The ring goes
    when the pick closes and under the Esc menu. `--no-target-outline` turns the ring off for comparison.
    Result:
32. **Falling rocks and effects move smoothly at ×1** (your report; landed f37d6e6; in the first build after 039).
    Your save `ffx_030-baaj-underwater` (`.scratch/owner-2026-12-05/baaj-underwater/`): walk forward at ×1 and watch
    the rocks fall before the Sahagin. They should glide, not step at 30 fps; a short hold can remain where the game
    itself is slow to update there (it makes only 3-4 updates a second at the worst moment). Also any battle's spell
    and hit effects at ×1. `--no-smooth-3d` shows the old drawing for comparison.
    Result:
33. **Rikku's goggle lenses are glass** (your report; landed a48bc2d; in the first build after 040). Your save 32
    (`.scratch/owner-2026-12-05/klikk/`), Rikku's arrival in the Klikk fight, both looks: her eyes show through a
    tinted lens; before, the lenses were solid blue. The moment she takes them off (the scene after Klikk) is still
    unchecked: a save from after Klikk would show it.
    Result:
34. **You can walk after starting or loading, in the game's camera** (your save 41; landed 0c56e9a; in the first build
    after 040). Load save 41 (or start fresh) and walk at once, without touching the operations menu. Before, the
    leader stood still until a camera mode had been changed once. This was likely also the "couldn't walk" in save 33: the zero turn came in with the camera modes (37280ec), so builds 033 and 034 both had it until a camera mode was changed once.
    Result:
36. **No black screen after the Wakka and Lulu movie (ILL_us)** (your save 44; lane B42; landed 3b8d11d; in the first
    build after 041). The movie view now lets go within 1 s whenever the game's movie is gone, however it ended. Your
    black screen didn't happen on the test boxes, where the game keeps running unfocused (yours stood still about
    13 minutes), so this fix targets the likely cause rather than a reproduced one. Load save 44 at ×4, let the movie
    play (try clicking away from the window during it), and see that the village comes back. If it stays black, send
    the log: it now says "no longer the game's movie", "before its picture showed" or "closed".
    Result:
37. **Fiends' turn-order pictures framed by body shape; Kimahri as a foe head and shoulders** (lane B37; landed
    f1919aa; in the first build after 041). Each fiend and aeon is framed one of four ways: head and shoulders for
    upright bodies, head and front for four-legged ones (Dingo, Condor), the middle for round ones (flans, the Larva),
    or all of it (the elementals). Kimahri as a foe in Besaid, and Biran and Yenke on Mt. Gagazet, now show head and
    shoulders like his party picture, not a body with the top third empty. Look at the turn bar in any battle, the
    Kimahri fight especially.
    Result:
38. **First person turns Tidus, at his eye height** (lane B39; landed 108406d; in the first build after 041). In the
    operations menu's First person, turning the view with the mouse or stick turns Tidus too, so he walks where you
    look; standing, a quarter turn takes about 0.3 s. Nothing turns him during a scene or a battle. The eye sits at his
    head, not about a foot above it (your report). Settings › Controls, "First person turns the leader", turns it off.
    Try it on Besaid beach: turn, walk, talk to someone in front of you.
    Result:
39. **Brotherhood's tassels hang from the hilt** (your save 46; lane B46; landed 1731095; in the first build after
    042). In the cutscene your save 46 opens on, the two cloth tassels on Tidus's sword no longer stretch across the
    picture or blink out; they hang from the hilt and swing with it. The cause was FFXU's, not the game's: the tassels
    are a second part of the sword model, and FFXU moved them with the sword twice. Load save 46 and watch the first
    15 s.
    Result:
40. **Item and gil notices in the lower middle** (your request; landed 5cbe5e1; in the first build after 042). The
    notices for items, gil and key items you pick up now sit centred across the screen, about four fifths of the way
    down, and rise into place from below instead of sliding in from the left. Open any chest (Besaid beach has two).
    A message window opened at the same moment draws over them.
    Result:
41. **Temple flames and the Besaid falls at normal speed, at any game speed** (your reports; lane B43; landed a12a0f1;
    in the first build after 042). At ×1.5, ×2 or ×4 the lamp flames in the Besaid temple's Monks' Chamber and the
    Besaid falls (in the Garuda battle and on the path above the beach) no longer flicker or flash; they play at the
    game's normal pace while everything else runs fast. At ×1 nothing changes. Settings › Game, "Flickering lights at
    normal speed", turns it off. Your save 51 (Valefor and Garuda) at ×2 shows the falls.
    Result:
42. **Plants in the wind and grass on the ground** (your picks A and B; lane R6; landed da8a520; in the first build
    after 042). In Remastered the game's own plants bend in passing gusts of wind, let light through their leaves and
    vary a little in tint; plants under water sway with a current instead. Grassy ground near the paths grows real
    blades of grass. Walk Besaid's beach, the crossroads, the valley and the village. Settings › Graphics, "Foliage":
    Off, Low or High (High by default). Entering a room can hitch once for a moment while the grass is set up.
    Result: 2026-12-06, gallery views: the crossroads grass looks good; the beach, the beach underwater and the
    valley underwater show no visible difference beyond slight movement; tall trees sway windier than the grass;
    "underwhelming", more plant life expected (bushes, ferns, sea grass, moss, lichen), not sure it all works. Lane
    R9 `flora` checks each part, fixes the wind by plant size and adds generated plant life.
43. **Painted rooms line up with their doors at any window shape** (your save 62; lane B51; landed 178f763; in the
    first build after 043). In rooms with a painted background, the 3D doors, props and people now sit on their
    painted places at 4:3, 16:9 and wider windows such as yours (about 2.23:1), as the camera pans or sways. Past 16:9
    the painting's sides are filled with a soft, darkened blur of its own edges instead of black. Load your save 62
    (the Liki's door) in your usual window. At 16:9 nothing changes.
    Result:
44. **GPU upscalers for movies, and for the game below 100% Render scale** (lane B45; landed 996217b; in the first
    build after 044). Settings › Graphics › Upscalers picks how full-screen movies are scaled up: Off (bilinear),
    Lanczos, AMD FSR 1 (the default, at 80% sharpness), NVIDIA NIS or Anime4K (Fast or Quality). "Apply to: Movies and
    the game" also scales the game picture whenever Render scale is under 100%; the menus stay sharp at full size.
    Watch a CG movie (the Luca one on save 22, or any) with FSR 1 and then Off, and look at faces and edges. The
    side-by-side gallery at http://x-boss:10435/ffxu/upscalers/index.html is waiting for your picks.
    Result: 2026-12-06, gallery: none picked ("I mostly cant see a difference"). The game below 100% measures clearly
    sharper with FSR 1; movies (1280×720, ×1.5) barely change, NIS looks broken and the gallery shrank its pictures.
    Lane B55 `upscale-check` verifies each upscaler, fixes NIS, and rebuilds the gallery with pixel-exact crops.
    2026-12-06 01:50, rebuilt gallery: FSR 1 for all three. B55 landed ecedb1f: NIS's half-texel shift fixed, Anime4K
    resamples with Lanczos-2, and a windowed movie is now drawn 1:1 (it was stretched 1820 to 1821 px). Default stays FSR 1.
45. **Mouse aim follows each battle's target keys** (lane B49; landed b6ae6dc; in the first build after 044). Each
    battle's camera sets which arrow keys walk the target cursor along a side and which swap sides. The mouse now
    matches it: hovering walks the cursor along the side you point at and never swaps sides, and clicking a body on
    the other side swaps and picks that one. Try it in the Kimahri fight and the Garuda fight, where the camera turns,
    and in any ordinary fight.
    Result:
46. **Third person nearer, with see-through scenery** (your request; lane B41; landed ca284c5; in the first build
    after 044). Third person now sits about a third as far back as before, and a wall or tree between the camera and
    Tidus thins to a fine dither around him instead of hiding him. The mouse wheel (or the operations menu's row)
    sets the distance from 0.45× to 10×. Tab locks the cursor to the camera; with the lock on, E answers a choice and
    Q backs out, W/S move a choice's cursor, and at a Cloister the skip offer takes E and Q too. R recentres. In the
    Free camera the wheel sets the field of view. Walk Besaid's village and the beach in Third person; talk to the
    save sphere with the lock on.
    Result:
47. **The battle results over the world, in glass** (your request; lane B50; landed 0625f45; in the first build
    after 044). In Remastered the battle results now sit over a frosted picture of the place you were in before the
    battle, as the Esc menu does; Settings › Graphics › menu backdrop picks Glass, Blur or Dim. Classic keeps its
    gradient. Win any fight in Besaid and watch the results open and close (no flash on closing).
    Result:

48. **Sensor and Scan in battle** (your request; lane B48; landed ad86671; in the first build after 045). With
    Sensor (Wakka's or Tidus's Sensor weapon, or Valefor) aiming at a fiend shows its HP in the target row, and a
    panel shows its weaknesses, statuses and the game's help line. After Kimahri's Scan, a popup shows HP, Strength,
    Magic, the four elements and immunities, and that fiend keeps showing its HP when aimed at. Without Sensor
    nothing is shown. Try a fight with and without a Sensor weapon (your save 51 has one), and Scan a fiend.
    Result:

49. **Names past the limit show in red** (your request; lane B53; landed d1ccb67; in the first build after 045). On
    the naming screen (a new game's "Name Tidus", an aeon, the airship password) you can now type past the limit,
    up to twice it: the extra letters are red, the box and the counter turn red, and Confirm, Enter and the pad's
    confirm do nothing until you delete back to the limit. Try typing a long name, then backspacing until it fits.
    Result:

50. **Shadows in Remastered** (lane R7; landed 1458816; in the first build after 045). Characters, props and
    the room cast shadows from the room's own light, in Remastered only. Settings › Graphics › Shadows: Off, Low or
    High (High by default). Walk Besaid's beach, the village and Kilika: shadows should move with the character and
    match the light, and setting it back to Off should remove them at once. Classic stays shadowless.
    Result:

51. **Battle tutorials sit where the game puts them** (lane B47; landed c68347f; in the first build after 046).
    A battle tutorial window now sits bottom-centre, as the game places it, not in the top left. A known Al Bhed
    Primer letter shows in pink: on a Primer pickup line, say if that pink matches the game's. On a number entry
    the digit you're on is marked. Fight a tutorial (the one on Besaid) and check the window sits at the bottom
    and stays readable. At 16:9 a bottom subtitle now moves left to clear the party panel by 12 px (lane
    ui-small, landed 72d16f9; it was 27 px over); at wider shapes it stays where the game puts it.
    Result:

52. **Underwater look in Remastered** (lane R8; landed 2e032c8; in the first build after 047). In Remastered the
    game's underwater overlay is gone in the Besaid fight and at Baaj, replaced by our water. The first 6 m stays
    clear. Classic, and Underwater Off, keep the game's overlay. Settings › Graphics › Underwater. Fight the Besaid
    underwater fight and walk your save 30 at Baaj. Say if the water is too dark, and if any scene still shows the
    old overlay.
    Result:

53. **Skip FMV button** (lane B60; landed 06c3704; in the first build after 047). While a movie plays, move the
    mouse: a "Skip FMV" button shows in the lower left, in both looks, and hides again after 2.5 s without a
    move. Click it and the movie ends where the game lets it be skipped. `--skip-fmv=off` turns it off, and so
    does Settings › Graphics › Movies › "Skip FMV button" (lane ui-small, landed 72d16f9; it shows "(command line)"
    when `--skip-fmv` overrides it). Try the opening movie or the Luca one (dev save 22).
    Result:

54. **Soft ground shadows under characters** (lane B57; landed 9f9c9ce; in the first build after 048). In
    Classic, and in Remastered with Shadows Off, every character near the camera now has a soft shadow on the
    ground, long and pointing away from the room's light, that bends over slopes and splits under striding legs.
    Remastered Low and High keep only the real-time shadows. Walk Besaid's beach (dev save 7) in Classic. Say if
    the shadow is too dark or too light, or wrong in any room. Rooms with a flat painted background get none yet.
    Result:

55. **Opened chests look opened on the map** (lane B58; landed 8752f06; in the first build after 048). On the
    minimap and the room map (M), a chest you've opened is drawn dimmer and hollow, and no longer pinned to the
    minimap's edge; a closed one stays solid gold. It's read from the chest itself, so it stays right after a
    reload. Open a chest on Besaid (dev save 6 has two), then save and load. A chest with rewards left (the Kilika
    temple one) stays closed until it's empty.
    Result:

56. **The sphere grid screen, and a skippable sphere grid tutorial** (lane B32; landed 6fec6c8; in the first build
    after 049). Open the sphere grid from the field menu: FFXU draws the grid around the cursor and follows it,
    zooms in three steps, and shows the game's own panels and node help. On the Al Bhed ship, Rikku's sphere grid
    tutorial now skips with Ctrl+Shift+Right like any other cutscene, ending with you in control. Try your saves 33
    and 34 (the ship), and the grid on any save. Say if a panel shows a raw `#id` instead of a name.
    Result:

57. **More plant life in Remastered: ground cover, moss, bushes, sea grass, detail** (lane R9 `flora`; landed
    559f8bf; in the first build after 050). The checks after your foliage feedback (item 42): the wind now scales
    with a plant's size (tall trees sway less than grass), light comes through leaves from any side, and five new
    layers grow by rules: ferns and clover on grassy ground and path edges; moss and lichen on damp stone and cliffs
    (never on paths, sand, towns or indoors); fuller bushes and fern crowns; sea grass, kelp and coral under water;
    wildflowers and fallen leaves near the camera. Walk Besaid's beach, the crossroads, the valley (under water) and
    the village, then Kilika's woods (developer save 15). Settings › Graphics, "Foliage": Low halves the density and
    drops the near detail. Your gallery picks (keep / change / drop per layer) are still open at
    `http://x-boss:10435/ffxu/flora/index.html`. GPU +0.34 ms at the crossroads with everything on.
    Result:

58. **The opening's black and credits, a Remastered campfire, smooth fires at speed** (lane B59 `intro-fire`;
    landed 1f23496; in the first build after 050). Start a new game with "Skip intro" off. The opening now starts on
    black with the game's title-card credits, then fades in. In Remastered the campfire is a soft layered flame with
    embers and firelight on the ground, and Kilika's braziers (developer save 18, the temple) get the same flame; the
    S.S. Liki's lamps stay the game's. The pyreflies there are FFXU's own (the ones from build 033). At ×2 and up,
    animated textures blend between frames instead of flashing. `--fire=off` on the command line brings back the
    game's fire (no Settings row yet). Say if the pyreflies are too many: ours are far denser than the game's (compare
    `http://x-boss:10435/ffxu/intro-pyreflies/index.html`); toning them down is a one-line change.
    Result:

59. **A debug launcher on `~`, and a test helper with a Cloisters tab** (lane B44 `debug-launcher`; landed b25e548;
    in the first build after 050). Press `~` anywhere (developer builds only): a launcher opens with the debug tools,
    and "Test helper" opens a window whose first tab is Cloisters. Pick a cloister: "Warp to it" puts you at its
    door; "Warp + skip" solves it with or without the Destruction Sphere. Try Kilika and Djose (both pass on the
    test box); Bevelle and Zanarkand weren't run live yet. Besaid needs "Keep" from a run of your own save (no
    developer save walks there). Esc closes it; the game sees no keys while it is open.
    Result:

60. **Anti-aliasing in Remastered** (lane B63 `anti-aliasing`; landed 1908cc3; in the first build after 051).
    Settings › Graphics › "Anti-aliasing": Off, FXAA, SMAA (the default), MSAA 2× or MSAA 4×; it changes at once.
    Your saved settings get SMAA once, since the old row did nothing; pick Off again and it stays Off. Look at Tidus's
    hair and the palm fronds on Besaid's beach, and the village roofs. Classic keeps the game's picture (the row
    reads "Off (Classic look)"); movies and the menus are never smoothed. On OpenGL, MSAA falls back to SMAA and says
    so. Cost at 1080p: SMAA +0.08 to +0.11 ms GPU, FXAA +0.03, MSAA 4× +0.12.
    Result:

61. **Debug launcher › Room graph** (lane B64 `room-graph`; landed a0d029e; in the first build after 051). Press `~`,
    then "Room graph": every room (329) as a dot in its region (23, laid out roughly as the world map), lines for the
    exits between rooms (arrows where an exit only goes one way), your room marked in gold and centred. Drag to pan,
    the wheel zooms, `F` fits all, `C` goes back to your room, type a place or map number in the search box; hover a
    room for its exits, click it for details. The first open reads the game files for about half a second, then it
    is cached. Say whether the regions sit where you expect them. Only exits a room's script names directly are
    lines, so a few story jumps (the airship's destinations) are missing.
    Result:

62. **Fires, prop shadows and sea grass fixes** (lane B65 `look-fixes`; landed e9181c8; in the first build after
    052). Remastered only. In Kilika's temple (developer save 18) the braziers show only the new flame, not the
    game's flat card behind it. The opening campfire's light now reaches less far (cheaper by about 0.11 ms of GPU);
    say if the rock or the party look darker than in 052. In the Besaid valley (`bsvr00`), Shadows Off then High
    keeps the plants' shadows. In Kilika woods (save 15), no sea grass grows on the river's reflection.
    Result:

63. **Less power when minimized or behind another window** (lane B61 `background-power`; landed 68af256; in the
    first build after 052). Settings › Display › "In the background": Save power (the default) or Full speed.
    Minimize FFXU while it plays: the game, its clock and the music keep going, but Unity draws 1 frame in 10 and
    the GPU goes nearly idle (25% → 0.5% busy on the test box); behind another window it runs at 30 fps. Click back:
    full speed at once. The whole process still uses about 1.5 cores minimized (was about 2.4): most of that is the
    game's own threads, which a native follow-up will quiet. Wayland sessions can't see a minimize (30 fps only).
    **Updated** (lane B69 `hidden-power`, landed b521402, in the first build after 055): minimized now uses about
    0.9 of a core (the game's own update and an ffx-host thread floor are most of it). Minimize in a battle while a
    spell plays and restore: the effects should be there on the first frame back, and a save made while minimized
    should show that room's picture.
    Result:

64. **Lua mods with live reload** (lane B62 `lua-mods`; landed 2e5c761; in the first build after 053). Settings ›
    Mods › "Mods folder" opens `<data>/mods/`. Copy `samples/mods/hello-ffxu` (a panel with the party's HP) and
    `samples/mods/battle-log` (toasts at each battle's start and end) from the repository into it; they appear on the
    Mods page at once. Edit `hello-ffxu/main.lua` while playing and save: the panel changes within a second, with no
    restart. Break it (a syntax error) and save: only that mod stops, its error shows on the Mods page, and the game
    plays on; fix it and it comes back. Guide: `docs/modding.md`. The panel and toasts look as you'd like?
    Result:

65. **Battle camera picker** (lane B52 `battle-cameras`; landed bd923a3; in the first build after 053). Settings ›
    Game › "Battle camera controls" (off by default). In a battle, press `.` or the pad's L3, or hover the small tab
    at the top middle: a slim toolbar steps through the shots the game picks from while no one acts (7-9 a
    formation), with Auto to give the camera back. An attack or a spell still plays its own camera, then returns to
    your shot. Try a real pad's L3, and switch the setting off mid-battle (the game's camera should come back at once).
    Result:

66. **Room graph: Warp** (lane B66 `room-warp`; landed be47e9f; in the first build after 054). Use a save you don't
    mind changing (a warp runs the room's own arrival event, which can move story progress, and the game autosaves on
    arrival; loading an earlier save is the only undo). `~` › Room graph, click a room, then Warp on its card: you
    arrive at its entrance with control. Try a room far ahead in the story, one in another region, and Warp with the
    field menu open or in a battle (the button greys with the reason). Warp is mouse-only for now. Do the rooms you
    land in work, and does the card say clearly what a warp changes?
    Result:

67. **Atel scripts view** (lane B68 `atel-view`; landed d3470ad; in the first build after 054). `~` › Atel scripts:
    the room's script on the right (instructions with native names), its workers on the left (camera and actor
    badges, the ones that moved lit, waiting ones dimmed), the live PC highlighted. Pause, then Step 1: one update
    runs and the PCs move. Try it in a battle (the controller chips switch scripts), search (`/`, e.g. a native name
    or `0x46`), keyboard, mouse and pad; Esc closes and the game plays on. Is it readable and useful?
    Result:

68. **Room graph by keyboard and pad** (lane B72 `graph-keys`; landed bdbfee3; in the first build after 055). `~` ›
    Room graph: arrows (or the D-pad) move a selection ring between rooms, Enter opens the card, Tab/↓ walk its rows,
    Enter on Warp warps. Right stick pans, triggers or PageUp/PageDown zoom, RB (R1) centres on the current room, `/`
    (pad Y) searches: press `/`, type part of a name (say `bsvr`), ↓, Enter, then Enter on Warp. The hint line at the
    bottom should match the device you last used. Does it feel quick, and can you reach the room you want?
    Result:

69. **Switch Classic / Remastered while playing** (lane B67 `live-look`; landed f2ef9bb; in the first build after
    055). Press F7 anywhere (field, battle, the Esc menu, the field menu), or use Settings › Graphics › Look. The
    whole picture flips on the next frame and the game keeps running: foliage, flora, shadows, fire, pyreflies,
    underwater, anti-aliasing. Press it a few times in Kilika's woods and at the opening campfire. The first switch
    to Classic can stutter once (about 24 ms); later ones shouldn't. Does Classic look like the original, and does
    any part stay in the wrong look?
    Result:

70. **Hotkeys stay quiet while you type** (lane B74 `hotkey-capture`; landed 523c84bf; in the first build after
    057). A test can't type on a real keyboard in the player, so this needs your hands. `~` › Room graph, press `/`,
    type `m-` and press F9: the search should read `m-`, and the room map, FPS display and frame times should stay
    put. Then Esc (leaves the search), Esc (closes the graph), M: the room map should open. Do the same in the Atel
    view's search (`~` › Atel scripts) and in the game's name entry (rename an aeon or Tidus). Also hold a direction
    through a room change: you should keep walking on the other side.
    Result:

71. **Atel breakpoints and a story-progress watch** (lane B73 `atel-breaks`; landed 127f74e1; in the first build
    after 058). `~` › Atel scripts. Select a line and press B (or F9, pad Select/R3) to set a breakpoint on it: the
    game pauses before that instruction runs, Step 1 goes on one instruction, Resume carries on. "Break on story
    change" in the watch bar pauses when story progress changes (or becomes the value you type). F9 and R3 here must
    not open frame times or the room map. Does it stop where you expect, and does the game carry on normally after
    you clear the breakpoint?
    Result:

72. **Click to move and click to talk** (lane B70 `click-to-move`; landed 17e8a56f; in the first build after 058).
    In the field, left-click (or tap) the ground: the leader walks there around walls and props. Hover a person or a
    save sphere: it's outlined; click it to walk up and talk. A click over a menu (Esc, `~`, F12, the field menu)
    doesn't walk, and nothing walks while you type in a text field. Your stick or keys take over at once. Try Besaid
    village and a 2D room. Known: a click on the lagoon floor walks you into the water (the game takes over); clicking
    an exit walks you out of the room. Does it go where you clicked, and does it ever talk to the wrong person?
    Result:

73. **F7 without the first-press stutter** (lane B75 `look-switch`; landed 6c3a66e8; in the first build after 059).
    In Kilika (or any busy room), press F7 to switch to Classic and back a few times, starting from each look. The
    first press in a room should no longer stutter visibly (it was about 24 ms of work; now 12-14 ms going to Classic,
    up to about 17 ms going back to Remastered at Kilika). In Classic, Settings › Game rows for remaster parts (KO'd
    fighters, Item pickups) read "(Classic look)" and are greyed. Does any switch still hitch?
    Result:

74. **Operations menu: the description no longer covers the rows** (lane `ops-help`; landed b3e17b13; in the first
    build after 059). Open Operations (`\`) and move down the list with the arrows or the wheel. The rows scroll inside
    the box (thin bar on the right), the cursor's row stays in view, and the description sits in its own three-line
    area under the rows, above the key hints. Long names and values ("Camera lock (Tab)", "Off: scenes take over")
    wrap within their row instead of running under each other. Is any row hidden, cut or overlapped at your size?
    Result:

75. **Effects cost less on update frames** (lane B76 `fx-capture-cost`; landed d3f97519; in the first build after
    060). Nothing should look different: the effects (fire, sparks, pyreflies, battle magic) are built from the game's
    draws as before, only with less work. Their share of a game update in Besaid fell from about 3.3 ms to 0.9 ms
    (Classic Besaid 276 → 302 fps on x-left). Walk Besaid and fight a battle with spells in both looks: does any effect
    look different, flicker, or go missing?
    Result:

76. **Any window shape: wide, ultrawide, portrait, and resizing** (lane B11 `viewport`; landed 7819de01; in the first
    build after 061). At 16:9 nothing should change. Resize the window to other shapes (ultrawide 21:9 or 32:9, 4:3,
    tall or portrait) and drag its edges:
    - the 3D view keeps the game's 4:3 box and adds view at the sides when wider (above or below when taller);
    - menus, the battle HUD, saves, F9/F12 and the welcome card stay in a centred box instead of running to the
      far edges;
    - wide cutscenes have the strips past 16:9 blurred and darkened (Settings › Display › Cutscene width: 16:9, 21:9
      or Full);
    - movies have a soft, dim wash of the movie in the bars, not hard black;
    - resizing should not flash the whole window black (a one-frame dark strip on a growing edge can remain on X11).
    Does anything get cut off, stretched, or land in the wrong place at your window shapes?
    Result:

77. **The opening's pyreflies follow the game's own** (lane B79 `intro-pyreflies`; landed 89d67ac0; in the first
    build after 061). In Remastered, the pyreflies in the opening (the Zanarkand campfire, before and after the cut,
    and again after New Game) are now one soft, smoky pyrefly for each of the game's own: the same number in the
    same places, moving the same way (5-6 near Brotherhood's hill, 1-2 far over the ruins, 3-4 after the cut), not a
    cloud of bursts. Fiend deaths are unchanged. Watch the opening in Remastered and switch with F7: do they sit where
    Classic's do, too many or too few, and do they look right?
    Result:
78. **Pause while minimized, and a frame limit when unfocused** (lane B81 `min-pause`; landed 69530e3f; in the
    first build after 061). Settings › Display has two new rows under "In the background": **Pause while
    minimized** (Off by default) pauses the game and its sound only while the window is minimized, never when it is
    just behind another window; **Frame limit when unfocused** (30 by default; 15, 30, 60, 90 or Unlimited) caps the
    frame rate while another window has focus. Turn Pause on, minimize during a battle, a cutscene and a movie for a
    while, and restore: does everything pick up where it stopped, in sync, with no jump? Is the CPU use low while
    minimized? (Saved play time still counts while minimized; that's a follow-up.)
    Result:
79. **Characters cost less to pose** (lane B77 `pose-cost`; landed 92730060; in the first build after 061). Nothing
    should look different: characters, NPCs, cloth and moving map parts are posed as before, by a faster path (a
    Burst job for the bones, and map parts that didn't move are skipped). Posing fell by 65-70% of its share of an
    update; Classic Besaid 298 → 330 fps on x-left. Walk Besaid and Luca, watch a cutscene and fight a battle in both
    looks: does any character, hair, cape or moving map part look wrong, stutter or freeze?
    Result:

80. **Besaid's waterfalls remastered** (lane R10 `falling-water`; landed 49f36401; in the first build after 062). In
    Remastered, Besaid's falls (the field by the falls and the Valefor and Garuda battle) are the game's own water
    strips drawn smoothly at every frame rate and game speed, with soft, wispy mist and foam where they land; no
    flashing at ×1.5 or ×2. Classic keeps the game's. Settings › Graphics › Falling water (Remastered or the game's).
    Walk developer save 11 to the falls (or your Besaid save), and fight the Valefor and Garuda battle, at ×1, ×2 and
    ×4: does the water flow without steps or flashing, and does the mist look soft, not like discs?
    Result:

81. **F7 says which look you switched to** (lane B86 `look-toast`; landed 32912938; in build 063). Pressing F7 shows
    a short note at the top centre, "F7 Look: Remastered" or "F7 Look: Classic", for about 2 seconds, over the field,
    battles, menus and movies. Press F7 a few times in the field, in a battle and with a menu open: is the note easy
    to read, out of the way, and gone soon enough?
    Result:
82. **Party HP turns orange when it's low** (lane B94 `hp-orange`; landed 9dcea8a0; next build). In battle, a party
    member's HP number and bar turn orange below half their HP and a deeper red-orange at a quarter or less; KO keeps
    its own colour. Let an enemy hit someone down past half, then a quarter, and heal them back: are the two colours
    easy to tell apart from each other and from KO, and readable on the panel?
    Result:
83. **A developer switch that hides the sky** (lane B88 `sky-toggle`; landed 55a0dd64; next build). F12 › "Hide the sky"
    (or start with `--no-sky`) takes the sky away and leaves flat grey behind the room. Try it at Besaid's falls and in
    a battle: does only the sky go (sea, palms, distant city and far scenery stay)? Rooms worth a look: Luca's stadium
    outskirts (ptkl02/06) and Zanarkand (znkd05).
    Result:
84. **Quick saves get short names** (lane B103 `quick-names`; landed 16c4261e; next build). Each quick save is now
    called Q-1, Q-2, … in order, and a number is never reused, even after old quick saves are rotated out or deleted.
    The name shows in the load list, the "Quick saved: Q-24" note, the details pane, the Keep and Rename prompts and the
    "Before loading" undo saves. Quick-save a few times, then open the load list: can you tell them apart and refer to
    one by its name (e.g. "Q-52")? Older quick saves made before this build have no number and keep their old label.
    Result:
85. **Room changes no longer stutter on plants, and Classic runs faster** (lane B83 `frame-leftovers`; landed 9aa7cf91;
    next build). Remastered rooms with plants used to freeze for 60-80 ms while the grass and ferns were set up; that
    work now spreads over a few frames (worst frame about 5 ms). Classic does less work every frame (Kilika temple 273 →
    319 fps on the test box). Walk between Besaid's village and beach in Remastered, and through Kilika's woods: is the
    step into each room smooth, and do the plants still appear?
    Result:
86. **A comparison pane when you change weapons or armour in battle** (lane B80 `gear-compare`; landed 52327977; next
    build). In a battle, open Equip › Weapon (or Armor) and move the cursor: a small pane beside the command window
    shows the piece you wear and the one under the cursor, with the abilities it adds (+, green) or drops (−, red), and
    power or crit when they differ. Try both looks and a large Interface scale (130%): is it readable, and does it stay
    clear of the party panel, help line and CTB bar?
    Result:
87. **CTB avatars outlined from what is drawn, not by colour** (lane B87 `portrait-outline`; landed 478ccbb7; next
    build). Lulu's hair pins used to lose their outline on some frames. Avatars are now drawn at twice the size with
    smoothing and outlined from their real shape. In a battle with Lulu, watch her CTB avatar for a while: do the pins
    keep their outline every frame, and does any avatar look blurred or doubled at your screen size?
    Result:
88. **The F12 and F9 developer panels are a sensible size again** (lane B101 `dev-panel-scale`; landed 3026098b; next
    build). Since 062 they grew to about twice their size on large screens. They now stay at their 1080p size and grow
    gently above it (×1.12 at 2580×1343). Open F12, Shift+F12 and F9 at your usual window size: right size, sharp text?
    (Known: the long "Host memory" line can run past the F12 panel's edge; noted for a fix.)
    Result:
90. **The room map shows all of Kilika and Besaid again** (lane B96 `minimap-kilika`; landed 7be9d705; next build).
    In Remastered, the room map dropped most docks, huts, stairs and the woods' path to Pilgrimage Road (the moss
    look swapped their materials). Open the room map in Kilika's dock and woods and in Besaid's village, both looks:
    is every building, bridge and stair there? The map now blurs the scene behind it like the Esc menu. Developer
    builds show "Map N · room" beside the title (Settings › Interface › Show room number; off in release builds).
    Result:
91. **Kilika's torches hold still at game speed ×2 and ×4** (lane B97 `torch-bob`; landed 67a0253b; next build).
    The Remastered flames on Kilika's dock and square torches bobbed up and down at higher game speeds; they now sit
    on their bowls at every speed. Walk Kilika's dock at ×1, ×2 and ×4: do the flames stay on their torches, and does
    F7 to Classic and back leave them in place?
    Result:
92. **Third person: a bigger see-through window round you, and a size setting** (lane B104 `see-through-size`; landed
    e39c7fc6; next build). In Third person, scenery between the camera and Tidus now fades in an oval round him on
    screen instead of a small cone, the floor under him stays whole, and other characters never fade. Operations
    menu (`\` twice) › Camera › "See-through size": Small (20% of the view), Half (default) or Large (75%). Walk
    Besaid village and Kilika's houses in Third person at each size: right size? Does anything underfoot vanish?
    Result:
93. **Clicking a worker's hammer talks to the worker** (lane B99 `click-props`; landed 8be0328b; next build). In
    Kilika, clicking a hammer (or any prop a person holds) walked you to an odd spot. Now a held prop belongs to its
    holder: hover outlines them both, and a click walks you to the person and talks to them. Try Kilika's workers by
    the houses (your save 79), both looks.
    Result:
94. **Kilika woods: still air, vines, and stone paths with relief** (lane R12 `kilika-woods`; landed 6e47a0f5; next
    build). Remastered. The woods' plants no longer sway in a sea breeze (the trees shelter them; Besaid's wind is
    unchanged). Vines hang from branches and climb trunks where there is headroom over the path. The paved path
    has stone relief from the game's own path texture, with small plants in its joints. Settings › Graphics ›
    "Vines" and "Path detail" turn each off. Walk the woods (your save 86): does it read as a still jungle? Vines in
    the way? Known: Djose highroad's smooth rock floor also gets the paving relief; say if that's unwanted there.
    Result:
95. **Underwater: Kilika's inn and tavern dry, and a choice of looks** (lane B93 `underwater-2`; landed c654fe64;
    next build). Kilika's inn and tavern no longer look underwater. In real underwater rooms and battles (Besaid's
    lagoon fight, Sinspawn Echuilles), Remastered hides the game's own underwater overlays and draws its own:
    Settings › Graphics › Underwater: Clear (default: far fog, gentle blue-green, soft caustics), Atmospheric (deeper,
    nearer fog) or Off. Classic is unchanged. Pick a look in the gallery
    (http://x-boss:10435/ffxu/underwater-2/index.html) or here.
    Result:
96. **Damage numbers on Sin's Fin, and a UI width choice for wide screens** (lane B84 `battle-hud`; landed
    9bf27aaf; next build). On very large or displaced targets (Sin's Fin, your save 69) the damage numbers were
    buried off the bottom of the screen; now they sit on the visible body, and hits off screen or behind the camera
    are pulled inside the edges. Settings › Display › "UI layout": Full width (default, as now), Wide HUD with 21:9
    menus, a 21:9 box, or a 16:9 box. Try save 69 (Wakka's Attack, Lulu's Thunder) in both looks, and each layout
    on your wide screen.
    Result:
97. **Kilika dock: the cutscene starts in view, not behind "Preparing the next area"** (lane B95 `load-hold`; landed
    95a39a1f; next build). Arriving at Kilika (your saves 71 and 72), the dock cutscene used to play its first ~2.7 s
    (camera pan, voices) behind the loading screen. Now the game waits for the room before it starts, and nearby rooms
    are loaded ahead of time, so the room shows at the cutscene's first frames (save 71: 7.6 s → 0.4 s after the
    room change; save 72: 5.3 s → 2.1 s). Try saves 71 and 72 and a few room changes: do cutscenes start in view? Any
    new pause or stutter at a room change? Known: on a preloaded room the game may run a few frames (with sound)
    behind the old room's picture.
    Result:
98. **Shops: an FFXU shop window you can click** (lane B102 `shop`; landed ca760ab0; next build). Item and weapon
    shops now open in FFXU's own window (Remastered and Classic): Buy / Sell tabs, rows with price and how many you
    hold, the amount window, the compare pane for gear, and "Equip it now?". Click a row to buy or sell; the game
    still does every buy and sell itself (FFXU never writes gil or items), and keyboard and pad work as before. Try
    the Kilika weapon shop (your quick save 23), O'aka, and Rin: does it read well, and does any click do something
    you didn't ask for? Known: not yet tried at Wantz.
    Result:
99. **No loading screen flashing up at a battle's end** (lane B106 `results-load-flash`; landed d21c7d6f; next build).
    After a battle, "Preparing the next area" used to flash up over the results screen or on the way back to the
    room (5 of 10 battles). Now it stays hidden while the results cover the screen and for half a second on the way
    back; a slower return (a first visit, ×4) still shows it after about a second instead of a frozen battle picture.
    Fight a few battles at ×1 and ×4, win and flee, both looks: any flash left? Known: a story battle that ends in
    another room and a game over were checked in tests only.
    Result:
100. **Many-part bosses and Phoenix Down on KO'd allies** (lane B92 `multipart-battle`; landed e66b331e; next
    build). Bosses made of several parts (Sinspawn Echuilles, Geneaux) now get an order-bar picture and a target
    row per part, from the game's own lists. Phoenix Down and other revive items now list every KO'd ally (your
    bug: Lulu was missing once the cursor left the KO'd ally). Try Echuilles and Geneaux, and a revive with two
    allies down: are all the parts and all the KO'd allies there, and nothing that can't be targeted?
    Result:
101. **Faster message skip** (lane B98 `msg-skip`; landed 20f994da; next build). Pressing Confirm on a field line
    that the game holds for a while (no choice, no voice) now closes it much sooner: a Besaid line went from 3.9 s to
    0.43 s at ×1. The first press still only finishes the text crawl; choices and voiced lines are untouched. Talk
    through a few people in Besaid and Kilika: does skipping feel right, and does any line close before you read it?
    Result:
102. **No plants on floors, plinths and stalls in towns** (lane B100 `kilika-flora`; landed 37ac64f7; next build).
    Grass, ferns and moss no longer grow on made floors (rugs, paving, stall boards) or in towns. The plants on the
    statue plinths in the Kilika temple square (your save 92) are gone, and so are the floating bush islands at the
    Kilika woods entrance. Natural ground (Besaid island, Mi'ihen) keeps its grass. Walk Kilika and Luca in both
    looks: any plant left where it shouldn't be, or bare ground that should be green?
    Result:
103. **Lua mods can draw their own windows** (lane B91 `lua-api-2`; landed 1bf846c4; next build). Mods that say
    `api = 2` can place windows anywhere on screen (text, bars, buttons, lists, PNG pictures), bind their own keys
    (listed under the mod in Settings › Controls), keep data across live edits, and read the battlers, gil, story,
    room and look, with events for battles, turns, damage, rooms, menus and items. Editing a mod's file while the
    game runs reloads it in about half a second. The bundled "Encounters" mod shows it: press H in the field for its
    window (battles won, fled and lost, gil from battles). Mods cost 0.05 ms a frame. Play a few battles with it on:
    do its numbers match what happened, and does anything a mod draws get in your way?
    Result:
104. **Water you can see into, with reflections** (lane R11 `water`; landed 205aac67; next build). In the
    Remastered look, still water (Kilika's dock, Besaid's lagoon, Luca's harbour, the Kilika woods river) is clear:
    you see the seabed, pilings and plants under it, fading with depth, and the shore and the sky reflect in it.
    Settings › Graphics › Water: Classic, Clear, or Clear with reflections (the default); Reflection quality: High or
    Low. F7's Classic look draws the game's own water as before. Cost on x-left at Kilika's dock: Clear +0.03 ms GPU;
    reflections +0.5 ms GPU and +0.8 ms main thread. Walk those four places in both looks and try each Water row:
    does the water look right (no dark edges at the shore, no reflections of things that aren't there), and is
    anything under the water that shouldn't show?
    Result:
105. **Won weapons and armour turn in 3D on the results screen** (lane B107 `drops-3d`; landed 193e5775; next
    build). In the Remastered look, gear a battle drops shows as small slowly turning 3D models under "Equipment
    won", made from the game's own models, beside the list. With many rows (six members, eight pieces) the models
    give way instead of covering rows: none at 16:9 and 21:9, 6 of 8 with "+2 more" at 4:3. Settings › Interface ›
    3D spoils turns them off. Classic keeps the game's list for now; Classic on by default and the game's 2D item
    icons are the next lane, as you asked. Cost on x-left with the results open: +0.08 ms main thread, +0.05 ms
    render, +0.08 ms GPU. Win a few battles that drop gear (Luca's Garuda, Mushroom Rock Road): do the models match
    the items, and do they read well at your window size? Tiles under 64 px cut their names short.
    Result:
106. **Kilika's road and temple: fires, plants and the white cone** (lane B110 `kilika-road`; landed 665d66dc; next
    build). Your saves 90-92. Every Remastered fire now sits on the game's own fire, one for one, in every room that
    has one: no doubled, missing or moving flames (the check counted 187 of 187 in 24 rooms; about 100 were missing
    before). Fires no longer vanish when you turn the camera in Third or First person. Sea plants no longer cover the
    dry pilgrimage road (map 65), and the white cone in the temple courtyard is gone (it was one of 8 rooms with that
    fault). Walk the Kilika road and temple in both looks and both cameras: is every brazier lit once, in place, and
    does anything still float, flicker or vanish? Fire sizes are still set by hand per room; making them follow each
    fire's own size is the next fire lane.
    Result:
107. **The Formation page in the Triangle menu** (lane B117 `formation`; landed ed6bf998; next build). FFXU now
    draws the game's Formation page in both looks: the active three on top, the reserve below, with HP, MP, a low-HP
    tint and a SWAP mark on the member you picked. Locked members (the story's fixed ones) and absent members are
    greyed and can't be swapped. Pick one, then another, to swap them with the keyboard, pad or mouse; Back cancels a
    pick, then closes the page. It works at 16:9 and 21:9. Cost on x-left: nothing while it's shut, about +0.6 ms GPU
    while it's open. Open it in a few places (early with two members, later with seven): do the swaps land where you
    expect, and does the page read well in both looks? One known quirk is the game's own: the keyboard can still swap
    a locked member where the mouse refuses.
    Result:
108. **Only the game's high textures** (lane B112 `texture-high`; landed d1d72427; next build). The game's core loaded
    its textures at a quarter size (Tidus 256×256 instead of 1024×1024) because FFXU's private settings file said
    Low. FFXU now writes High into that file on every boot and keeps your other lines (language, volume). The
    pictures FFXU draws already used the full-size textures, so nothing should look different; frame time, load
    time and memory stayed the same (Besaid 3.37 ms main thread, 2.41 ms GPU). Start the build once with your usual
    language and volume: are they still as you left them?
    Result:
109. **Battle targeting, the Party button and a Back tab** (lane B85 `battle-menu-ux`, your 14:45 and 18:52 notes;
    landed 597020bd; next build). Hovering a body, a target row or an order-bar portrait only lights it (ice white);
    clicking aims, and clicking the aimed one again confirms. Once you confirm, nothing else can move the aim, so a
    Cure meant for the party can't drift onto an enemy (live: Cure 10 of 10 on the party, Attack 3 of 3 on the enemy).
    Picking is by the body's own pixels, so cloth, Lulu's braids, hidden parts and Sin's fin all count, and outlines
    follow bodies under water. A Party button at the right of the tabs opens the swap list (greyed, with the reason,
    when there's nobody to swap), and a ‹ Back tab steps back one level in every sub-menu. Cost with outlines on:
    +0.19 ms GPU, +0.11 ms render. Try a few battles with the mouse (Besaid, Sin's fin, Echuilles under water): does
    the outline sit on the body, and does every click do what you meant?
    Result:
110. **A round see-through window** (lane B115 `see-through-circle`; landed ba04cc05; next build). In Third person,
    the window that shows the leader through walls is now a true circle at every window shape, sized by the
    leader's height: operations menu › Camera › See-through, Small, Normal (the default) or Large. Walk behind a few
    walls and pillars (Kilika's houses, Besaid's village and lodge) with each size, at 16:9 and a wide window: is the
    circle round, and is Normal the right default size?
    Result:
111. **Pyreflies sized to the fiend, and Geneaux's death** (lane B109 `pyrefly-count`; landed 77d3168e; next build).
    Remastered: a fiend's death releases pyreflies by its body size (a small fiend 12, Lord Ochu 64, at most 192 at
    once), each with a smoke trail. Sinspawn Geneaux's body now fades over 16 updates and plays FFXU's pyreflies
    instead of the game's own; Classic keeps the game's death. Cost on x-left: one big death +1.4 ms GPU, three big
    deaths at the cap +3.5 ms GPU (main thread 8.7 ms mean, 12.5 ms p99). Kill a few small fiends, Lord Ochu and
    Geneaux: do big fiends look right with more pyreflies, and does Geneaux's death look finished?
    Result:
112. **Softer bumps on smooth floors** (lane B113 `relief-strength`; landed 60d67be7; next build). Remastered's path
    detail now reads real tile joints and carvings, not painted grain, by one rule for every room: smooth tiles go
    nearly flat, rough cobbles keep their bevels, and indoor floors are calmer. Across all 224 3D rooms the mean tilt
    fell from 0.93 to 0.07; Mi'ihen's hard-edged patch is gone. Cost +0.04 to +0.12 ms. Walk the Kilika cloister of
    trials, the Kilika and Besaid temple steps, Kilika woods and the Mi'ihen road: are the floors right now, and do
    carvings (the Kilika emblem) still stand out?
    Result:
113. **Weapons belong to their holder** (lane B108 `weapon-group`; landed 7ba63910; next build). In battle, the
    CTB avatars now draw each character's weapon in its current pose, inside the avatar's outline, and the face
    stays framed as before (a long sword or lance is cut by the edge, not reframed). Target and hover outlines go
    around the character and weapon as one shape, and hovering or clicking the weapon picks its holder (field hover
    too). Off-camera battlers keep animating in their avatars, and round bosses such as Sinspawn Geneaux fit their
    avatar with the outline. Fight with Auron, Kimahri and Lulu (long weapons) and Geneaux in Kilika woods: are the
    avatars and outlines right?
    Result:
114. **Character shadows you can see in Remastered** (lane B114 `char-shadows`; landed 29aead62; next build). You
    said the party's shadows were hard to see. A census of 74 rooms found three causes and fixed each by one rule:
    the sharp shadow area now covers the usual camera distance, the biases no longer shrink limbs off the feet,
    midtone dirt and stone keep their shadow, the sun stays between 38° and 62° high, and flat-lit or 2D rooms use
    the soft ground shadow instead. Clear shadows went from 37 to 55 of 74 rooms (High); cost is flat. Walk Besaid
    village and temple, Kilika port and woods and the Mi'ihen road in Game and Third person, Shadows High and Low:
    are the shadows visible and grounded, with no flicker as you cross lit and dim areas?
    Result:
115. **The Esc menu's map and a bug report key** (lane B111 `pause-info`; landed 6c3f6456; next build). You asked for
    the room's map and where you are in the Esc menu's empty left panel, and an in-game bug report. Open Esc in a 3D
    room, a 2D room and a battle: the left panel shows the room's map (3D rooms), the place, your play time and the
    last save. Then press Insert anywhere (field, battle, a menu, a cutscene), type what went wrong and press
    Ctrl+Enter: a toast says where it went (`reports/` in the data folder, one folder per report with a screenshot,
    the map, a quick save, your last save, the game state and the log). Esc in the box throws it away. Does the
    panel read well at your UI scale, and does anything you type reach the game? The Esc menu's first open is still
    slow (lane B123).
    Result:
116. **60 fps movies, live FSR 3** (lane B119 `movie-fsr3`; landed cc86c4de; on by default from the build after
    085). You picked live FSR 3 for all four gallery clips and asked for it on by default (2026-12-07). Settings ›
    Graphics › Movies › "60 fps movies", Remastered only, default On (settings saved before also switch to On once).
    Watch two or three movies with talking (the opening, Wakka and Lulu at Besaid, a Sin attack): is motion smoother
    with no smearing at cuts or on faces, and do the lips stay in time? It falls back to 30 fps above ×1 speed. The
    gallery with matched clips is http://x-boss:10435/ffxu/movie-fsr3/index.html.
    Result:

117. **Smooth hands, and High-detail field models (experimental)** (lane B116 `hands-smooth`; landed 8796b7e1;
    next build). Your 22:05 answers: smooth hands by default, high-detail models as an experiment, never in battle.
    (1) Settings › Graphics › "Smooth hands", Remastered only, default On: look at Tidus's and Yuna's hands up close
    (the Besaid temple or the airship bridge). Are the blocky fingers gone, with no seams at the wrist? (2) Settings ›
    Graphics › "High-detail field models (experimental)", default Off: turn it on in the airship bridge or Kilika and
    look at the party's faces, hair and clothes. Wide sleeves and skirts stay stiff, and Kimahri's fingers don't move
    yet (both noted in the setting's help line). Battles always use the usual models. F7 switches back to Classic.
    Result:

118. **No more blue band across Kilika's sea** (lane B120 `clear-gaps`; landed a8d5e2bf; next build). In Port Kilika
    (the harbour, map 46) look out to sea in Third person: the dark-blue band between the water and the scenery
    behind it should be gone, in both looks. The fix is one rule for every room, so any other place where you saw the
    background colour through a gap at the horizon should be closed too.
    Result:

119. **Fires sized from the game's own** (lane B122 `fire-sizes`; landed c39a08e9; next build). Every Remastered fire
    now takes its size and height from the game's own fire in that spot, instead of hand-set numbers per room. Look
    at a few: Kilika's road and temple braziers, Besaid, and if you are there, Home and the Bikanel wreckage (these
    last two are brighter than the game's faint smoke; a softer look is a follow-up). Too big, too small, or right?
    Result:

120. **3D spoils in Classic, and the game's item icons** (lane B121 `spoils-classic`; landed e072f91c; next build).
    Win a battle in Classic: the turning 3D spoils now show there too (Settings › Interface › "3D spoils" works in
    both looks). Item rows now carry the game's own small 2D item icons: battle results, the battle Item/Use/Mix lists,
    Field Menu › Items, the item shop's Buy and Sell tabs, and the sphere grid's Use Sphere panel. Are the icons the
    right ones, crisp, and lined up with their rows?
    Result:

121. **The Esc menu opens without a stutter** (lane B123 `menu-open`; landed 3c165417; next build). Since build 025,
    anything added after the Esc menu moved the whole menu layer to the front, so every page was rebuilt in the frame
    it opened (14-33 ms of the menu's own work). Now the menu's first open costs about 2-4 ms, and the release checks
    it every build. Open Esc several times in a 3D room, in battle and on the title, with toasts, Insert's bug report
    and the Saves page over it: does it open smoothly, and does everything that should be on top stay on top?
    Result:

122. **No grass in paving indoors, or on towns, ships, snow and ruins** (lane B126 `indoor-tufts`; landed 13c06381;
    next build). The tufts, moss cushions and ferns that grew in path joints now follow one rule: only open natural
    rooms keep them (13 of 224 rooms: Besaid, Kilika's woods and road, Mi'ihen, Luca's park, Mushroom Rock's edge).
    Look at the Besaid temple, the Kilika cloister, Luca, Mt. Gagazet and Mushroom Rock Road (`kino07`): no plants in
    the paving there; and Besaid's or Kilika's paths still green. Does any place now look too bare, or still wrong?
    Result:

123. **Ambient occlusion that works** (lane B124 `ssao-normals`; landed 5dccfb80; next build). Remastered's ambient
    occlusion (soft shading where walls meet floors, under furniture, around characters' feet) drew nothing before:
    none of FFXU's shaders gave it depth and normals. Now it does, with a row in Settings › Graphics › "Ambient
    occlusion" (On by default in Remastered; Classic is untouched). Look at a dark interior (the Besaid temple), a
    bright outdoor room and a battle, with it on and off: grounded and softer corners, no dark halos at edges, no dark
    rim against the sky? Too strong anywhere? It costs about 0.1 ms of GPU time.
    Result:

124. **Water re-taken, and the mirror only where it shows** (lane B127 `water-2`; landed a316aa75; next build). The
    water gallery (http://x-boss:10435/ffxu/galleries.html, "water") has new pictures and clips taken after the depth
    fixes: Clear and Clearer now see into the water, and Besaid's shore is soft. Your earlier notes there are kept.
    The planar mirror is now skipped while the scene hides the water, for example under Luca's Number 5 Dock deck
    (about 0.5 ms less main-thread work there). The "Reflection quality" row is gone: Low cost the same as High.
    Turn the camera at Luca's docks and Besaid: does the reflection ever pop in late, flicker, or go black?
    Result:

125. **Fewer hitches: bug reports, the Esc menu, restoring from minimized** (lane B129 `ui-hitches`; landed 015138f9;
     next build). Filing a bug report (Insert, then Ctrl+Enter) no longer stalls on its pictures; the first Esc open
     in a room and the first open after a UI-scale or window-size change no longer make their map still and
     backdrops on the open frame; restoring the window from minimized no longer waits up to 50 ms for fresh effects.
     The room map and minimap keep their animated water and fire after F7 or a Foliage change. Try: file a report,
     open Esc right after loading a save, change Settings › Display › UI scale then press Esc, minimize and restore.
     Any stutter left? One known: the quick save's notice picture still decodes on the main thread (about 12 ms).
     Result:

126. **Battles without repeated errors; the 3D spoils and loading models after a fade** (lane B130
     `log-exceptions`; landed 268083f3; next build). Every battle used to log about 300 copies of one error from the
     CTB portraits after the first fiend faded (unseen, but it cost work each frame); now none. The loading screen's
     model and the results screen's 3D spoils rebuild their draw lists when a material goes away, instead of
     throwing. Try: a few battles with fiends dying, then the results screen; anything drawn wrong or missing in the
     CTB portraits, the spoils or a loading screen? (Release checks now fail on a repeated exception in a log.)
     Result:

127. **Fires as bright as the game's own** (lane B131 `fire-looks`; landed e1ac6220; next build). Every Remastered
     fire's strength, opacity, smoke and flicker now follow one rule from the game's own fire in that room, so Al
     Bhed Home's and Bikanel's wreckage fires are faint smoky wisps again while Kilika's road braziers, Luca and
     Guadosalam stay bright; Besaid's cloister antechamber shows its upper wall sconces again. Try: Al Bhed Home,
     Bikanel, Kilika road, then F7 to Classic and back: do the fires match the game's? Known: the Kilika temple,
     Besaid temple lanterns and Remiem's brazier are a little dimmer than the game's (next fire lane); and should
     Remiem's fire stay blue-violet as in Classic (Remastered draws it orange)?
     Result:

128. **An enemies and formations editor, and file mods** (lane B134 `enemy-editor`; landed 225efd5b; next build). Dev
     builds: `~` › Enemies editor lists all 361 monsters (stats, a turning 3D model) and the 96 battle fields with
     their formations; edit a value, Save, and the next battle uses it (**Fight it** starts one). Saves go to your
     own mods folder (`<data>/mods/ffxu-editor/`), never the game folder; Revert removes them. Mods can now replace
     game files too (Settings › Mods says which take effect at the next start), and Lua mods can read a monster
     (`ffxu.data.monster`). Try: raise a Besaid fiend's HP, Fight it, then Revert. Known: the kernel tables and
     text editors come next; a file replaced while the game reads it can still give a mismatched size.
     Result:

129. **The room graph in 3D** (lane B137 `room-graph-3d`; landed 429a4ffd; next build). Dev builds: `~` › Room graph
     now opens in 3D on your room: all 329 rooms placed roughly as Spira lies, zooming smoothly from Spira to a
     region to one room. Left-drag orbits, right or middle drag pans, the wheel zooms; the keys and pad from check 68
     still work, and Tab switches to the old 2D view. Exits are coloured by what the scan can prove: always open,
     opened by story progress, partly open, or unknown (about 294 of 677 are unknown, on purpose: it no longer guesses
     Open when a room's own scripts could switch an exit off). Rooms the warp refuses are crimson, with the reason.
     The first open reads the game files for about a second; later opens are instant. Try: open it in Besaid, zoom out
     to Spira and back, warp somewhere through a card. Known: label layout costs about 3 ms while the region view is up.
     Result:

130. **Fires matched to the game's brightness on screen** (lane B136 `fire-screen`; landed c1c6ac5f; next build).
     Each Remastered fire's strength now comes from how bright the game's own fire looks on screen in that room (a
     short probe just after you enter a room, then nothing), by one rule for every fire. Kilika's temple braziers,
     Besaid's temple lanterns and Remiem's brazier are no longer dimmer than the game's. Smoke shows only where the
     game's fire is smoky. Try: Kilika temple, Besaid temple, Remiem, Al Bhed Home, then F7 to Classic and back: does
     each fire read about as bright as the game's? Known: Al Bhed Home's corridor and one Bikanel wreckage fire read
     brighter than Classic; the flame colour turns pale against daylight (Kilika road). Remiem's stays orange until
     you answer check 127; `--fire-hue=game` shows its blue-violet for one run.
     Result:

131. **Esc, M and Start no longer go dead after a sphere or choice window** (your bug, lane B139 `cloister-stuck`;
     landed b8b67674; next build). Hidden FFXU panels (the bug report box, the Settings lists built off screen) took
     the keyboard focus from an arrow key, and every FFXU hotkey then read as typing. One rule now refuses focus to
     anything not on screen, for every panel. This also removes build 085's 23-24 ms frame after filing a bug report
     (12 ms now). Try: in the Kilika cloister, use a sphere or choose "complete it manually", then press Esc, M and
     the pad's Start while walking; also Enter or pad South on the title's Load page and on a save sphere's Save page.
     Result:

132. **Kernel tables and text editors** (lane B138 `kernel-text-editor`; landed c33f779c; next build). Dev builds:
     `~` › Kernel tables shows the game's 30 data tables (items, abilities, shops, ...) grouped, with search, what each
     field means, the original value beside your edit, and Save/Revert. `~` › Text shows all 458 text documents in all
     8 languages side by side, control codes as tags, with search and Save/Revert. Edits go only to the `ffxu-editor`
     mod; tables and menu text need a restart (the windows say so), scene and battle lines apply at the next load.
     The editors follow the game's language when Settings › Text language is "Game default". Opening is quick now
     (about 10 ms of main-thread work, the rest on a worker). Try: set Potion's power to 10, save, restart with mods on
     and use one in a fight; change one of Keepa's lines in Besaid and talk to Keepa; then Revert whole mod.
     Result:

133. **Painted 2D rooms rebuilt in 3D** (lane R13 `rooms-3d`; landed 2c635894; next build). In Remastered, 78
     painted rooms (806 layers) are rebuilt as layered 3D planes from the game's own camera, and the walk area is a
     real floor, so characters get real-time shadows and contact shading in those rooms too. From the game's camera
     a room should look the same as before; water, reflections and glow now read real depth. Classic and
     `--no-rooms-3d` stay flat. Try: kami01 (developer save 52: the back door opening, the party behind the
     counter), Luca's and Kilika's 2D rooms, Zanarkand's znkd12; F7 to Classic and back. Does each room look as
     before, and do the shadows sit right on the floor? Known: the camera can't move far yet (about 0.2 units before
     layers separate; a free-camera lane is next); the first 2D room of a run costs a few ms once.
     Result:

134. **Smooth faces in Remastered** (lane B143 `faceted-models`; landed 17c284ec; in build 091). Your kami04 report:
     faces showed their triangles in Remastered. The models were smooth; the ambient occlusion (soft shadow in
     creases) worked out surface directions from depth, one flat direction per triangle. It now reads the models'
     own normals. Try: developer save 52, walk to kami04, free camera close on Tidus's face (Remastered, High
     detail on and off), and any other close-up. Do faces and bodies look smooth, with no triangle pattern?
     Known: about 0.1 ms more GPU per frame with ambient occlusion on.
     Result:

135. **The bug report box wraps** (lane B144 `text-wrap`; landed 053950e5; next build). Your change: "bug report
     should word wrap". Try: open the bug report (Insert), paste or type a long paragraph with a very long word in
     it. Does the text wrap at word boundaries with the long word broken inside the box, a thin teal scrollbar
     once it's taller than the box, and the box following the caret as you type past the bottom? Plain Enter makes
     a new line and Ctrl+Enter saves. Same in the F12 Text editor and the Kernel editor's descriptions: a long line
     wraps inside its box.
     Result:

136. **Room graph mouse** (lane B147 `graph-mouse`; landed 11f43424; next build). Your change: "make left mouse
     pan, scroll zoom, right mouse move orbital camera, and often the camera rotation movements for the mouse
     (currently) feel backwards". Try: `~` › Room graph (3D). Left-drag pans and the ground point stays under the
     pointer; middle-drag pans too; right-drag orbits (drag right turns the world right, drag up tilts it more
     top-down); the wheel zooms toward the pointer; a left click without moving selects a room. `Q`/`E` and the right
     stick orbit the same way. Release a drag outside the window and move back: nothing keeps panning. `Tab` to 2D:
     left/middle-drag pans, the wheel zooms, right-drag does nothing. Do the directions feel right now?
     Result:

137. **The Remastered sea at Q-35** (lane B142 `water-3`; landed 386c1b92; next build). Your report: "the water
     clouds / effects" look bad. Try: load your quick save Q-35 in Remastered, look out to sea, then F7 to Classic and
     back. Does the sea keep a deep blue with ripples (not flat white cloud), with no hard wall at the horizon, and
     do the falls show no white cloud blobs? Also Besaid beach (lagoon and shore foam) and Luca's dock. Then pick a
     sea look (balanced, deep or bright) in the gallery http://x-boss:10435/ffxu/water-3/ (balanced is the default
     until you pick).
     Gallery answered 19:58: Balanced (the default; nothing changes).
     Result:

138. **Plants are there when a room appears, and reach twice as far** (lane B141 `foliage-distance`; landed
     e9eb73ac; next build). Your report: grass and plants pop in a frame or two after leaving Besaid's huts, and
     shrink away too close. Try in Remastered: walk out of the three huts on the right of Besaid village, then
     across the beach, crossroads and falls, and into Kilika woods or Mi'ihen. Are the plants already there as each
     room fades in? Down a long outdoor stretch, do plants stay about twice as far and still shrink away smoothly at
     the far edge? Also at ×2/×4, coming back from a battle, and after F7 to Classic (Classic and Foliage Off never
     pause or hold black). A white story fade should stay white.
     Known: debug warps (Room Graph) have no fade, so plants still appear over a few frames there.
     Result:

139. **Reserve members pose on the battle swap screen** (lane B145 `reserve-pose`; landed b386cd53; next build).
     Your report: reserve avatars stand in a T-pose. Try: any battle with reserve members (a 7-member save), open
     Party (the swap screen) in both looks, at 16:9 and 21:9. Does each reserve portrait play that character's own
     smooth battle idle at the same framing as the active portraits, with no T-pose flash or hitch on first open?
     Does it follow ×2/×4, freeze under Pause and Esc, and stop when the swap screen shuts?
     Result:

140. **The party picker: your party as posed 3D cards** (lane B150 `party-picker`; landed 167a0d2c; next build).
     Use a save with 3 members and one with 7, in both looks (F7), at 16:9 and at 21:9 or 4:3 if you can.
     1. Press Triangle, then choose Status, Abilities, Equipment, Overdrive and Sphere Grid in turn. Each shows the
        party as cards with 3D models in their battle idle. The game's cursor card is outlined in orange, members
        the game won't take are greyed (and refuse Confirm), all cards fit, and no head or weapon is cut off.
     2. Arrow keys and pad move; Confirm opens the right member; hover highlights; a click opens that member (a
        quick second click never confirms twice). Back and the mouse back button go back.
     3. In Status, L1/R1 or a click on a small model in the strip changes the member; the strip's highlight and the
        3D outline follow.
     4. In Items, Use an item: "on whom" hides the item list behind the cards; a click uses it once; greyed members
        refuse.
     5. Open and close a few times; F7 while open (also paused on Esc) restyles cleanly; idles freeze while paused.
     Expected: the picker always agrees with the game, and a click is the same as walking the cursor and Confirm.
     Known: the Status page itself is still the old text page (its own lane comes next).
     Result:

141. **Monster HP labels, damage numbers and target hands move smoothly with the model** (lane B146 `follow-smooth`;
     landed 5dcc0a8a; next build). Your report: Buer's and Kusariqqu's HP labels moved like 30 fps. Try: a Thunder
     Plains battle (Buer and Kusariqqu), Remastered and Classic, 90 or 144 fps, ×1 and ×2, with the `encounters`
     mod on and Sensor/Scan. Do the HP labels stay locked to each bobbing monster's head with no stepping or lag?
     Do damage numbers rise and fade smoothly, and do the target hands follow moving targets, also in the First,
     Third and Free cameras?
     Known: mods that read `ffxu.state.battlers[i].x/y` now get the drawn, blended head point (see docs/modding.md).
     Result:

142. **Load a save from anywhere: a cutscene, a movie, the Triangle menu or a battle** (lane B148 `load-anywhere`;
     landed 41fe84b5; next build). Your ask: no more restarting the game to load when stuck in a cutscene. Try: Esc
     → Saves in a cutscene, a movie, the Triangle menu and a battle, then Load (or Load the latest quick save).
     Does the prompt say what it leaves ("progress since your last save is lost", no quick save offered)? Does the
     loading screen cover at once with no flash of the old room, and does the save load cleanly, with the right
     music? F12 developer saves take the same route.
     Expected: loading is refused, with the reason, on the game's own save screen, during name entry, in a blitzball
     match and during a battle's game over.
     Known: a menu that asks "Leave?" on exit (the Sphere Grid) can time out after 30 s; nothing loads then.
     Result:

143. **Triangle › Items is the whole page, and Back no longer seems to need two presses** (lane B151 `items-page`;
     landed 76ca8d1e; next build). Your report: Back/Esc had to be pressed twice to close Items. Try: open Items on a
     save with items and press Back once. The top bar should light up gold with "▸ Use", the help line read "Use
     item." and the Back button "Close"; a second Back closes Items. Click a Potion, then a hurt member on the party
     picker's cards: they heal; a member at full HP refuses. Try Sort → Manual (swap two), Sort → Auto, Equipment and
     Key Items; double-click and spin the wheel fast (nothing is used twice); F7 for both looks.
     Known: FFXU's own labels on the page (hints, "Top bar focused") stay English when the game runs in another
     language.
     Result:

144. **Triangle › Equipment is a proper page** (lane B153 `equipment-page`; landed 29fd2fe9; next build). Your ask:
     "we need a better, proper UI". Try: open Equip on the Airship or at Mt. Gagazet; switch members with L1/R1 or
     the top strip and open each Weapon and Armour list. Names, auto-abilities and empty slots show; CELESTIAL marks
     only the seven celestial weapons (never Brotherhood). Hover a few: only the compare pane and coloured stat
     deltas change, not the game's cursor. Click one to equip it, then close the menu: the game's equipment matches.
     A double click or a click while the list scrolls equips once, the right piece. F7 for both looks; a 4:3 and a
     21:9 window.
     Known: when armour lowers max HP/MP, the game asks first and the page shows its current HP above the new
     maximum (the game's own state, not a bug).
     Result:

145. **F11 toggles fullscreen; movie side bars are a smooth blur** (lane B155 `f11-movie-fill`; landed ddb87a51;
     next build). Your ask: "f11 should toggle full screen" and less pixelated movie sidebars. Try: press F11 in
     the field, in the Esc menu (Settings › Display open) and during an FMV. It switches between borderless
     fullscreen and your last window size and place with no black flash, Settings › Display shows the new mode, and
     the movie keeps playing; three quick F11s bring back the same window. Play an FMV in a 21:9 window (60 fps FSR
     3 movies on): the side bars are a smooth darkened blur in Remastered and Classic, no blocks or banding.
     Known: the fill's GPU cost (0.095 ms reported) wasn't re-measured; on Windows, F11 from Exclusive returns as
     borderless.
     Result:

146. **Thunder Plains and other rebuilt rooms: soft short shadows, no grime** (lane B149 `room-shadows`; landed
     d1dcd06b; next build). Your report: "there are some shadow bugs" (kami01, devsave 52). Try: Remastered, devsave
     52 in the Thunder Plains Travel Agency; walk the room, the counter and the door with Shadows High, Low and Off,
     then F7 for Classic. Boots stay bright, NPC shadows aren't clipped at the edges of the walkable area, shadows are
     short and soft, and walls and props throw no long shadows or SSAO grime. Also look at Kilika (ptkl14, ptkl18),
     the Highroad (hiku00) and the S.S. Liki/Winno cabins (slik04, swin04). GPU in kami01 2.62 → 1.80 ms.
     Known: SSAO is now off in every rebuilt 2D room, characters there included (see Unblock Me); the light can
     snap when the rebuild stops drawing mid-room during a camera pan.
     Result:

147. **Blitzball, part 1: the match's windows and free-text names** (lane B154 `blitz-ui` slice 1; landed 044a415d;
     next build). Your asks: "prioritize the blizball interface", and "the player's name here shouldn't be drawn
     with a box around it, should just be free text". Try: the Luca match (your locker-room save, or devsave 24).
     Breakthrough, Action Commands and Pass targets open crisp and whole at the top left; the encounter log sits at
     the bottom left without covering the choice rows; the names beside the stat bars are outlined text with no box,
     in Remastered and Classic (F7). Hover a choice row: the game's cursor doesn't move; one click confirms once.
     Try 4:3 and 21:9. Known: at 4:3 the names sit a little above their stat rows and at 21:9 a little right (slice
     2's own HUD fixes both); halftime and the second half come with slice 2 (the map of the pool is slice 2 too).
     Result:

148. **Triangle › Abilities: a proper page with descriptions** (lane B152 `abilities-page`; landed c05227bf; next
     build). Your question: "Is there any description to go along with them or just a list?" Try: Triangle ›
     Abilities, pick a member. The tabs (Skill, Special, White and Black Magic) show each ability's MP cost and the
     game's own description; abilities you can't use are greyed. L1/R1 or the member strip switches members. Cure a
     hurt member: the target cards open, HP rises and MP drops; a full-HP member is refused. Try 4:3, 21:9 and F7
     (Classic). Also checked in Japanese.
     Result:

149. **Remastered fire: the cloister pit, brighter daylight flames, weapon fire** (lane B161 `fire-fixes`; landed
     2ad6728e; next build). Your reports: klyt10 cloister flames almost missing in Remastered; klyt01 flames pale;
     fire on weapons and gear left Classic. Try: Kilika Trials (klyt10): the fire pit burns across its full width in
     Remastered. Kilika road (klyt01) in daylight: braziers read vivid orange-gold, not pale. A battle with Lulu's
     Fire Moogle (or any Firestrike weapon): a smooth Remastered flame follows the weapon, with no Classic cards
     left over; F7 to Classic shows the game's own cards. Known: some narrow fires in bright rooms still read a little
     brighter than Classic.
     Result:

150. **Battle: deaths by the game's own kind, party CTB portraits, results equipment** (lane B160 `battle-fixes`;
     landed cf38c94e; next build). Your reports: pyreflies on machina (lchb02) and on the Oblitzerator, which also
     faded though a cutscene shows it next (cdsp02); Lulu's CTB portrait side-on (lchb02); Dinonix spiking for a
     frame (klyt00); results-screen equipment inside out (cdsp02). Try: a machina battle (Luca, lchb02): sparks as
     the game draws them, no pyreflies. A fiend battle: pyreflies and the fade as before. A boss killed last
     (Geneaux): pyreflies and a fade from a whole body. The Oblitzerator (cdsp02): it stays for the cutscene. Party
     CTB portraits face the camera (try Lulu). Win near water: the results equipment isn't inside out. Both looks
     (F7). Known: the Dinonix spike is the game's own pose (0 drawn faults in ~27,500 frames); the moomba's
     "ice/fire" name is the game's own text.
     Result:

151. **Shadows and outlines: flat cards, line-art halos** (lane B165 `shadows-outlines`; landed 643cc811; next
     build). Your reports: the lchb13 door threw a long hard shadow; dark outlines round Yuna (swin02), the Guado and
     Wakka (lchb07); shadows at ptkl18; faceted NPCs (kami04, ptkl18, lchb08). Try, in Remastered: the stadium
     corridor (lchb13): the door and hanging banners no longer throw blades of shadow, and characters and solid props
     still cast. The S.S. Winno deck at night (swin02) and the stadium (lchb07): no dark outline round arms and
     shoulders. Kilika (ptkl18) and kami04: smooth shading, one shadow per character. Grass near the camera keeps its
     shading. Classic is unchanged. Open: the blitzball sphere-pool cutscene in Classic (lchb08): is Wakka's face
     still faceted? If so, a save from just before it would let us picture it.
     Result:

152. **Small items: mini-games at ×1, the shop's Yes/No, room-screen videos, the lchb13 tint** (lane B163
     `small-fixes`; landed 03c14ed3; next build). Your reports: reset the game speed to ×1 during the Jecht Shot and
     other timed mini-games (swin02); the shop's yes/no stacked on the right (lchb01); the luca08 screen white; a teal
     tint at lchb13. Try at ×2 or faster: the Jecht Shot on the S.S. Winno and a blitzball match drop to ×1 and give
     your speed back after; Thunder Plains also holds ×1 for the whole area (the game reads the pad there all the
     time: say if you want that). A shop: Yes above No on the right; Esc means No. The Luca café (luca08) screen plays
     its video in both looks. The stadium corridor (lchb13): no teal sheet, and Tidus close to the camera isn't cut.
     Known: chocobo races, the butterfly hunt, Remiem and the cactuar and aeon rides don't drop to ×1 yet.
     Result:

153. **Blitzball, part 2: a map of the whole pool, free-text names and lines, the whole match** (lane B154
     `blitz-ui` slice 2; landed bbf5745c; next build). Your asks: "We need a blitzball map, also, the player's name
     here shouldn't be drawn with a box around it, should just be free text"; "we need to show directions for the
     other players (which way they are going) and need to show the whole 'field' as well." Try: the Luca match (your
     locker-room save, or devsave 24). A map of the whole pool shows all 12 players in team colours, each with an
     arrow for the way they are heading, and the ball; it matches the pool seen from above. It hides under the Esc
     menu at once, even while the game is held. Names and voiced lines are free text with no box; in Remastered
     they sit over a soft shade (Classic draws them as the game does). Play through halftime, the second half and
     the results. Try F7, 4:3, 21:9 and a resize. Known: on the halftime set-up menu the Lv column's rows are a
     little off; on the results screen the digits overlap the team names; the game puts some names right against
     the first HP digit.
     Result:

154. **Animation layer, lane 3: one seam for everything that reads bones** (lane B166 `anim-rig-seam`; landed
     f3dbe987; next build). Behind the scenes, for your approved animation plan: ragdoll grips, the camera's eye,
     ground shadows and blinking now read bones by name through one seam, ready for replacement models. Nothing should
     look different. Try: first and third person (the camera eye at the same height), a battle with a KO'd
     member's ragdoll and a held weapon, shadows under feet, and blinking, in both looks (F7). Say if anything moved.
     Result:

155. **Blitzball, part 3: the halftime and results screens line up, and the dock walk works** (lane B167
     `blitz-fixes`; landed 37b6970b; next build). The leftovers from check 153. Try the Luca match (devsave 24 or
     your save).
     - On the halftime set-up menu, every row of every column sits on the Lv column's row.
     - On the results screen, the score digits sit clear of the team names.
     - The scout list stays on one line.
     - In Remastered a bare Japanese name has a small gap before the first HP digit. Classic draws it as the game does.
     - Try 16:9, 4:3 and 21:9, and both looks (F7).

     Outside blitzball, game text columns now sit where the game puts them. For example, the save prompt's Yes/No is
     indented further. Say if any window looks off: save spheres, place lists, synthesis lists and button legends.
     The dialogue choice window doesn't move.

     Click-to-move now respects doors and gates the story closes. At the Luca dock (lchb13), clicking past the closed
     gate is refused, and talking to the attendant starts the match.
     Result:

156. **Animation layer, part 4: the game's moves on a stand-in body** (lane B168 `anim-retarget`; landed 47ac84ea;
     next build). A developer tool, not a feature to play with yet: later lanes put new character models on it.
     Start the build with `--anim-standin=all` (or `--anim-standin=c001` for Tidus only) on devsave 7, then devsave
     12 with `--battle=34,0,0`.
     - Every character is a plain blue and skin-coloured capsule figure that walks, runs, turns and fights with the
       game's own moves.
     - Feet stay on the ground without much sliding; weapons sit in the figure's hand.
     - Without the switch, nothing looks different from the last build, in both looks (F7).
     Result:

157. **Triangle › Status and Overdrive, the full pages** (lane B162 `status-page`; landed aef9e4dc; next build).
     Open the Triangle menu, then Status, then Overdrive, in both looks (F7) and at 16:9 and 4:3.
     - Status shows the stats with equipment bonuses, elements, status immunities, current statuses, gear with
       its abilities, AP and the next sphere level. Switch members with the strip or L1/R1.
     - Classic is navy like the game's, not teal; nothing is cut off under the member strip.
     - Overdrive lists all 17 modes with progress bars. Click a learned mode: the game selects it. A double click
       acts once. Unlearned modes show their progress only.
     - Back works as the game's does.
     Result:

158. **Water to the horizon, clean side fill, and the boat's travel map** (lane B164 `water-edges`; landed
     b769825a; next build). Your reports from swin02 and ptkl18.
     - Remastered, at sea or on the shore (swin02 deck, slik00, bsil00, lchb02): the water's reflections and waves
       run to the horizon, with no circle or sphere edge around the boat. F7 Classic still looks like the game.
     - 2D rooms at 21:9 (ptkl18, ptkl17, lchb09, lchb10), both looks: the side bars stay clean, with no 3D water,
       sky or effects drawn on them. Characters still walk across the edges.
     - The S.S. Winno's departure (swin02), both looks, 16:9 and 21:9: the parchment map of Spira fades in over the
       boat, with the dotted route, the moving boat and borderless "Besaid", "Kilika Port" and "Luca" labels.
     - Besaid beach (bsil00) at 21:9: the game marks it as an overlay room, so check nothing looks off there.
     Result:

159. **Animation layer, part 5: smooth stand-ins at any speed** (lane B169 `anim-drawn-moment`; landed 9eccc13e;
     next build). A developer tool, like 156. Start the build with `--anim-standin=all` on devsave 7, then devsave 12
     with `--battle=34,0,0`, at game speed ×1 and ×4, at 60 fps and at your monitor's rate.
     - The stand-in figures move smoothly at every speed: no steps, no jumps back, no pops when a move changes.
     - A sharp turn at ×4 sweeps round smoothly instead of cutting across.
     - Weapons stay in the figures' hands. A big NPC in Luca (n050) holds its prop a little away from the game's
       place; the hand lane fixes that.
     - Without the switch, both looks (F7) are as in the last build, including the moment a battle starts.
     Result:

160. **Missing scenery and widescreen pop-in** (lane B159 `missing-geometry`; landed 0a111edb; next build). Your
     reports from ptkl02, cdsp02, lchb01 and ptkl16.
     - Port Kilika (ptkl02), Remastered: the hut and the S.S. Winno are drawn, as in Classic; nothing see-through.
     - The Oblitzerator fight (cdsp02), both looks: the crane's boom and the machine's back engines are there.
     - Luca (lchb01) and the Kilika pier (ptkl16) at 21:9: the far-left flags and the people at the screen's edges
       stay drawn, with no popping as the camera moves. At 16:9 nothing changes.
     - Water rooms (Kilika woods klyt00, Besaid): the water's baked reflections still look as before.
     Result:

161. **High-detail field models move like the game's** (lane B158 `hd-faces`; landed 6edef14e; next build). Your
     reports from klyt11, klyt03, swin02, lchb03 and lchb13. Turn on Settings › Graphics › "High-detail field models
     (experimental)", Remastered.
     - Lulu (klyt11), Yuna (klyt03), Tidus (swin02) and Seymour (lchb03) move their mouths when they speak.
     - Lulu's braids hang and swing instead of sticking out; Yuna's sleeves and obi move; Wakka's hair (lchb13) moves.
     - Kimahri's eyes look ahead, not into his skull; his fingers and Yuna's thumbs bend the right way.
     - Shadows on faces and clothes: no pattern on Seymour's face. Self-shadow under the chin is a little softer.
     - With the setting off, and in Classic (F7), everything is as in the last build.
     Result:

162. **Triangle menu: faster strip, no first-open hitch, long lists scroll** (lane B171 `menu-leftovers`; landed
     686ee5ee; next build).
     - Open Triangle › Abilities or Items on a member page: the member strip's 3D figures still move smoothly, and the
       menu feels as quick as the others (main-thread work 10.8 → 8.9 ms on x-left).
     - The first Triangle open of a session has no hitch (26 → 14.5 ms).
     - Lists longer than their window scroll with the cursor, the wheel, the pad and a scroll bar you can drag: aeon
       targets past five (Items and Abilities), abilities, items, equipment, overdrive modes, learned abilities and
       Config.
     - Member names: with a real save, the game renames the party into the chosen language on load, and FFXU does
       too. Developer saves skip that step in the game as well, so a Western developer save under `--language=jp`
       shows garbled kana in both (that is what today's battle and blitzball pictures show).
     Result:

163. **No inside-out models** (lane B174 `backfaces`; landed a65c684c; next build). Your report from the B169 review
     run.
     - The Water Flan (Besaid, a flan battle), both looks: the swirly innards show their near side through the
       see-through body, not a hollow far wall. Other flans the same.
     - With `--anim-standin=all` (devsave 12, `--battle=34,0,0`): the stand-ins' heads are solid and lit, not hollow.
     - Seymour, Kimahri's hair and the aeons look as before or better: no holes where a thin part turns away.
     Result:

164. **Blitzball radar: their goal on the left, and bigger** (lane B175 `blitz-radar-2`; landed ed1525dc; next build).
     Your report from the B170 run.
     - In a blitzball match, the goal you score in is on the radar's left and your own on the right, in both halves.
       Coloured bars mark each goal.
     - The radar is about 1.4× bigger and stays clear of the stat boxes and the clock, at 16:9 and your other sizes.
     - When a keeper swims out, the radar doesn't tilt. Classic (F7) keeps the square look.
     Result:

165. **Mini-games at ×1 when the speed is up: clocks and blitzball** (lane B170 `minigames-1x`; landed d27668ca;
     next build). Your request: drop to ×1 for timed mini-games (B163 did Jecht Shot and Thunder Plains).
     - At ×2, play a Calm Lands chocobo course, the Remiem race, a Macalania butterfly hunt and a cactuar
       hide-and-seek. Each shows the toast, runs at ×1 while it's on, and goes back to ×2 about 2 s after it ends.
       Blitzball matches and drills now stay at ×2 (B190, check 178).
     - Walking, shops and battles (Thunder Plains random battles too) stay at ×2.
     Result:

166. **Animation layer, part 8: everything reads the stand-ins' bones** (lane B173 `anim-readers-2`; landed
     aa77f3cf; next build). A developer tool, like 159. Start with `--anim-standin=all` on devsave 12 with
     `--battle=34,0,0`, then devsave 7 in the field.
     - The turn-order portraits frame the stand-ins' heads; pyreflies rise from their bodies when one falls.
     - A falling stand-in ragdolls with its weapon in its hand, lies on the floor, and gets back up holding it.
     - Shadows sit under the stand-ins' feet; cloth and hair follow them.
     - Without the switch, both looks (F7) are as in the last build.
     Result:

167. **High-detail field models on the animation layer; drop "(experimental)"?** (lane B176
     `anim-b90-onto-layer`; landed 5b72a35f; next build). Turn on the high-detail field models in Settings.
     - Lulu and Wakka in Kilika (klyt11), Yuna in Luca (luca01), Seymour, Auron and Rikku in Guadosalam: mouths move
       with speech, braids, sleeves and hair follow, fingers bend the right way, Seymour's tilted head is right.
     - At ×4 and at a high frame rate they move smoothly, with no steps.
     - F7 to Classic and back, and a room change: the models come back right.
     - Kimahri's eyes in a close-up, and a ×4 cutscene with speech (the review's two things worth a look).
     - A decision: the lane and its review say the setting can drop "(experimental)". Still different from the game:
       battle keeps the normal models; only the jaw and blinks move (no brows or lip shapes); four of Yuna's cloth
       pieces hang still; Al Bhed Rikku has no high-detail model; about +0.2 ms against the setting off.
     Result: the decision is yes (the owner, 2026-12-09): the label is now "High-detail field models" (build 105).
     The tries above are still open.

168. **Sphere Grid: Move Here and Move & Sweep** (your Neon session, f3490b2f; build 105). Open the Sphere Grid on
     a save with spheres to spend.
     - Pick a far node and Move Here: the character walks there and never activates a level lock on the way.
     - Move & Sweep: it walks and activates every node it can pay for on the path, and stops before a lock.
     - Settings › Interface › "Vanilla sphere grid bg" switches between the game's background and ours.
     - The lane only ran Expert-grid saves live; a Standard-grid save is worth one try.
     Result:

169. **Party picker figures, weapons and Left/Right** (f3490b2f; build 105). Triangle menu › Party.
     - Each card shows the character's figure in the E33 style, with their weapon and armour.
     - Left/Right move between the character-select cards only, not elsewhere in the menu.
     Result:

170. **AP share at the end of a battle** (bf9a2540; build 105). Off by default: Settings › Game › "AP share".
     - With it on, every party member, reserves too, gets AP as if they had taken part; with it off, as in the game.
     Result:

171. **Subtitles without the black band** (B184 subtitle-look, 64ffe2c6; build 106). Your report 2026-12-09 luca01.
     - Subtitles, examine prompts, blitzball and battle tutorial/boss lines are clear semibold text with a thin dark
       outline and shadow. Try luca01 ("Datto…"), a dark room (Bevelle), Japanese text, the first Besaid tutorial.
     - Is it readable on bright and dark scenes? Settings › Interface › "Subtitle background" brings the band back
       (in both looks since B216).
     - Classic now uses the same bold face as Remastered (B216, your request 2026-12-10; check 204).
     Result:

172. **Destination arrow and bug reports over the map** (B183 minimap-2, d1eb6f89; build 107). Your reports
     2026-12-09 lchb18 and mihn00.
     - Luca bridge or Mi'ihen Highroad with a story objective: a pulsing red arrow on the minimap rim and on the big
       room map (M), pointing the way the game's own arrow does.
     - With the big map open (M), press Insert, type a note, file with Ctrl+Enter; Esc cancels without closing the
       map. Also try Insert over the Room graph and the Esc menu, and on the name-entry screen.
     - Big map on Mi'ihen: the legend lists creature dots, the objective arrow and opened chests.
     Result:

173. **Animation clips from mods** (B172 anim-clip-overrides, 6d8b0336; build 107). Animation layer part 7.
     - Copy `samples/mods/anim-wave` into your mods folder and stand still in Remastered: the leader's idle becomes
       a wave (right arm raised, forearm waving). Try ×1, ×2 and ×4: the wave follows the game's speed, smooth.
     - Try it with the high-detail field models on and off: the arm must wave upward, not hang upside down.
     - Classic shows the game's own idle; removing the mod (or reloading mods) fades back to the game's pose.
     Result:

174. **More mini-games at ×1, the Bevelle conveyor too** (B177 minigames-1x-3, 8e5f43a6; build 107).
     - At ×2, enter the icicles inside Sin, the Macalania Temple escape (the guards), Gagazet's ring throw, or the
       Bevelle Cloister conveyor (confirm the start sign): the toast "Game speed ×1 for the mini-game" shows and the
       game runs at ×1 while it is active.
     - The conveyor returns to ×2 about 2 s after each station, after a restart at the sign and on the last floor
       (not yet seen live: the test can't steer the ride).
     - Other Bevelle cloister rooms, the cloister pedestals, shops and normal walking stay at ×2.
     Result:

175. **Field flora on Mi'ihen, and flora back after a battle** (B179 field-flora, b43e6822; build 108). Your reports
     2026-12-09 mihn00 (1952, 1959, 2009).
     - Mi'ihen Highroad in Remastered: meadow tufts, grass clumps and small wildflowers instead of ferns; Kilika and
       Besaid jungle keep their ferns.
     - After a battle or a cutscene the flora is still there (it waits for the room's parts to show, then builds).
     - A rebuild may show one brief pop if the room's parts appear late (not yet seen live).
     - Your call: three indoor rooms with ground textures (bjyt10, dome03, dome07) now get tufts instead of ferns.
     Result:

176. **Menus part 2** (B182 menus-2, 1dd82c2f; build 108). Your reports 2026-12-09.
     - Triangle › Abilities: switch between a member with no abilities and one with many; the panel keeps one size.
     - Settings › Audio: the mouse wheel over a volume slider steps it like the arrows (5 %), the page doesn't scroll.
     - Settings reopens on the last page you used, from Esc and from the title, and after a restart.
     - Win a battle at ×2 or ×4: AP, gil and S.Lv bars rise smoothly to the exact totals.
     - Results: hover a won weapon or armour: a card shows its owner, Power/Crit and abilities.
     - Triangle › Equipment, both looks: the highlighted piece turns in the lower-right tile and stops behind Esc.
     Result:

177. **Saves newest first, both books from a sphere** (B187 saves-anywhere-2, 59766c88; build 108). Your report
     2026-12-10 mihn08 0019.
     - Esc › Saves › Anywhere: the newest save is on top whatever its kind (slot, autosave, quick save).
     - After any Anywhere load (quick load, the Anywhere tab, or load-anywhere in a battle), a save sphere opens on
       the Anywhere book; Left/Right or a click switches to Classic, and "New save" there writes a game save.
     - After a Classic load, a sphere can save on the Anywhere tab too. Left is Anywhere, Right is Classic.
     - Title › Load: "Copy autosave to a new slot" works even when a numbered save is newer.
     Result:

178. **Blitzball at your speed; battle intro music without a stutter** (B190 speed-fixes, b09cf352; build 108). Your
     reports 2026-12-10 (blitzball at ×1; mihn00_b intro music).
     - At ×2, play a blitzball match and the tutorial drills: no "Game speed ×1" toast; ×2 throughout, half-time and
       results too.
     - At ×2 and ×4, start a dozen battles (e.g. Mi'ihen Highroad): each battle's intro music plays cleanly, with no
       fade out and back in.
     - Other timed mini-games still drop to ×1 with the toast and give your speed back afterwards.
     Result:

179. **No wild vertices on a look switch** (B188 look-switch-mesh, 95b72133; build 108). Your report 2026-12-09
     mihn08 2348.
     - Walk across Mi'ihen Highroad (mihn07 → mihn08) with high-detail field models on, at ×1 and ×2, walking and
       paused, and press F7 again and again: no stretched vertices, no dark cloth ribbons.
     - Press F7 while crossing a room exit and right after a battle (Besaid, Kilika, Mi'ihen): cloth, hands and
       flora stay whole, with no one-frame spikes.
     Result:

180. **Battle visuals: outlines underwater, pyreflies, Scan, aeon KO** (B181 battle-visuals-2, 74f94a20; build 109).
     Your reports 2026-12-09, mihn00 2330, and mihn00_b 2233 (the Encounter counter mod's health bar over Scan).
     - In an underwater battle, target outlines sit on the bodies as they wobble.
     - A small fiend releases a few pyreflies, a big one many, from its body.
     - The Scan window covers mod windows; pause, the bug report and toasts cover Scan.
     - When your aeon is KO'd, it dissolves smoothly.
     - When you beat Belgemine's aeon (Mi'ihen or later), the body stays through the game's own departure dissolve,
       and the pyreflies start with that dissolve, not during your attack. Both looks. (Not run live here.)
     Result:

181. **Hair: Classic Tidus smooth, Wakka's hair steady, party hair moves** (B185 hair, 1cfbf5bb; build 109).
     Your reports 2026-12-09 lchb08 1857, luca06 1929/1930.
     - Classic, the Luca pool cutscene (lchb08): Tidus's and Wakka's skin and hair smooth, no flat polygons or
       speckles; ground shadows still on the floor.
     - Remastered, high-detail field models on, luca06 at ×1 and ×4: Wakka's pompadour stays pinned to the bandana
       and moves softly, never like jelly.
     - Walk Yuna around and turn: her hair trails a little and settles, never through her face or shoulders.
     - F7 to Classic and back: hair motion stops in Classic and comes back in Remastered.
     Result:

182. **Aeon preview card when summoning** (B189 aeon-preview, 013abbe8; build 110). Your report mihn02 0058.
     - In any battle where Yuna has aeons, open Summon (and Grand Summon if you have it). Moving over an aeon shows
       a card: its name, a turning 3D model or live portrait, HP/MP/Overdrive bars, 8 stats, Special Attack and
       Overdrive. Magus Sisters show all three sisters.
     - Keyboard, pad and mouse hover all move the card; no overlap at 4:3 or 1280×720.
     - F7 to Classic: the card turns navy like the other Classic windows.
     - The card hides when you summon, close the list, the battle ends or you press Esc.
     - Equip › Weapon/Armor: the compare pane is still beside the list.
     Result:

183. **Blitzball menus: names, HP, Mark card, techniques** (B180 blitz-ui-3, 783cbd4e; build 110). Your report
     bltz02 0039.
     - Set-Up and Set Mark: hovering a player (Tidus and Wakka too) shows their real name and real HP and stats.
     - Assign Positions: placed players line up with the other rows, nothing overlaps.
     - "Mark:": the comparison card sits in the bottom-left panel, clear of the opponent list; F7 gives it the square
       Classic frame.
     - Action Commands with Sphere Shot or Jecht Shot equipped: the Techniques card lists only pass and shoot
       techniques with their HP cost, greyed when you can't afford them.
     - In a match, Pass shows a green ring on the teammate the cursor is on; radar arrows turn smoothly.
     - A Save Sphere still shows "Play blitzball" / "Board airship" greyed on their own line; other choice windows look
       as before.
     Result:

184. **Battle fire on weapons** (B178 battle-fire, 2a69d7f8; build 110). Your reports 2026-12-09 mihn00 2002, 2010,
     2225 and 2233.
     - A Mi'ihen fight with Tidus, Auron and Lulu (Firestrike weapons), Remastered: flames sit along Tidus's and
       Auron's blades and follow swings and Auron's Bushido; Lulu's doll carries one flame.
     - No stray flames on heads, in the grass, on arms or shields, or floating in front of a monster (the Dual Horn)
       while a character is off screen.
     - Equip a different weapon mid-battle: no old fire left behind.
     - F7 to Classic: the game's own fire sprites, nothing doubled or missing.
     - Fire/Fira/Firaga, Overdrive explosions, monster fire and field torches look as before.
     - Tell me if the sword flames should be a denser sheet, or the game's own sprites, instead of four flames.
     Result:

185. **Effects bend only what is behind them** (B186 fx-reflections, 2d75111c; build 110). Your report mihn00_a 2356
     (Ifrit battle).
     - Summon Ifrit or cast Fire on Mi'ihen: the heat shimmer bends the scene directly behind the flames, never sky or
       sea pasted from another part of the screen.
     - The same in a 21:9 or 4:3 window, at ×2 and ×4, and with Anti-aliasing MSAA 4×.
     - Field fires and braziers (Kilika, the Al Bhed ship) and water look as before.
     Result:

186. **KO bodies lie on the visible ground** (B192 ko-ragdoll, 40c05759; build 111). Your report kino02 (Sinspawn
     Gui, bodies under the dirt).
     - Mushroom Rock Ridge, Sinspawn Gui, Remastered at ×1 and ×2: let Tidus and Yuna be KO'd. They lie on top of the
       dirt with no clipping, and get up cleanly after a Phoenix Down.
     - The same on a raised arena (Luca dock, Ochu's forest floor) and a deck (the S.S. Liki).
     - On the first KO of a battle there may be a short stutter (about 10-20 ms); it is a known follow-up.
     - F7 to Classic during a KO: the game's own KO pose, no ragdoll.
     Result:

187. **Grass only where the ground is grassy** (B199 flora-rooms, 99e6176f; build 112). Your report genk16 (thick
     grass on the Moonflow North Bank Road).
     - Remastered, Moonflow North Bank Road (`genk16`): the flagstones and road are bare; plants grow only on the
       verges.
     - Mushroom Rock (`kino04`), Guadosalam (`guad00`, `guad06`) and Zanarkand Dome (`dome03`): no grass.
     - Besaid (`bsil00`-`bsil03`, `bsvr00`), Mi'ihen (`mihn00`-`mihn08`) and the Moonflow south bank (`genk00`): grass
       as thick as before, including the sunlit yellow-green patches.
     - F7 to Classic: unchanged, no grass.

188. **Bold, readable subtitles** (B200 subtitle-weight, 502129c9; build 112). Your report genk13 (thin subtitle
     letters at 3440×1440, UI scale 0.80).
     - Remastered at 3440×1440, UI scale 0.8 and 1.0: a Moonflow cutscene (`genk13`, Kimahri) or Luca (`luca01`,
       Datto), a battle tutorial line, an Al Bhed line with pink letters and a prompt with a button key.
     - Letters are bold with a full white face, a thin dark stroke outside only and no shadow; the button key keeps a
       light see-through pill with no black side borders.
     - Settings › Interface › "Subtitle background" still adds the dark band in Remastered.
     - F7 to Classic: since B216 (check 204), the same bold subtitles as Remastered.

189. **Hair stays rooted on the scalp** (B198 hair-roots, 0d8d9e22; build 112). Your report genk16_a (Rikku's
     fringe bobbing at its base in battle).
     - Remastered battle with Rikku, Tidus and Yuna (Moonflow north bank): the roots stay on the scalp, Rikku's
       fringe no longer bobs at its base, no card splits or hangs off along a line, and the tips still sway.
     - The same at ×2 and ×4.
     - In the field, Yuna's hair still trails behind her when she runs, and Wakka's pompadour stays steady at ×4.
     - F7 to Classic: no hair motion at all.

190. **Petrified fighters turn to stone** (B193 petrify-look, fa5fb932; build 113). Your report kino04_a (stone
     status only froze the characters).
     - Basilisks on Mushroom Rock Road, Remastered, at ×1, ×2 and ×4: Stone Gaze turns a party member smoothly into
       rough, cracked grey stone, held weapons included. Soft or Esuna clears it smoothly.
     - A shatter crumbles into stone pieces beside the game's own effect, with no ragdoll.
     - F7 to Classic: the game's own flat grey.
     - Watch other spells and summons that tint characters: the game's own tint now shows for every effect that uses
       it, not only Petrify. Tell me if any of them looks wrong.

191. **Battle models hold together; small parts get a portrait** (B191 battle-models, de80ab4e; build 113). Your
     reports mihn04_b (Ipiria's vertices glitching) and kino02 (Sinspawn Gui's head with no CTB portrait).
     - Mi'ihen Oldroad, Ipiria, at ×1 and ×2 in both looks: watch its idle for about 10 s. No teal polygon or spike
       shoots from its mouth, and the tail and tongue never pinch.
     - Mushroom Rock Ridge, Sinspawn Gui, and Seymour Flux on Mt. Gagazet: Gui's head and the Mortiorchis each have
       a proper picture in the CTB bar.

192. **Faster Shoopuf ride, same water reflections** (B201 shoopuf-fps, 06b091a9; build 113). Your report genk10.
     - The Moonflow Shoopuf ride at ×1.5 (3440×1440, upscaler 2): smoother than build 109, about 20% more fps on
       x-left (191 → 233).
     - Water reflections in Kilika Port, Besaid and Luca in both looks: they should look as before. Where the
       mirror shows empty sky it now matches the sky colour instead of a brighter one.

193. **Remastered pyreflies in field rooms and cutscenes** (B197 field-pyreflies, 4d771002; build 113). Your report
     genk01 (replace the cutscene pyreflies with our new ones in Remastered).
     - Remastered at ×1, ×2 and ×4: the Moonflow south bank cutscene (genk01), Macalania (maca04), Zanarkand
       (zkrn01/03), the Farplane entrance and the Cavern of the Stolen Fayth. Trailing pyreflies are FFXU's smooth
       flies, one per game pyrefly, and move without steps.
     - Round glow motes and room glows stay the game's: Bevelle glyphs, Via Purifico, Home, Macalania Woods motes,
       Guadosalam orbs, the Farplane's ribbons and auroras.
     - Pyreflies: Classic, Effects: Classic or F7 gives the game's pyreflies back at once, even while paused.
     - Zanarkand's densest room has about 70 flies: tell me if it feels slower there.

194. **Smooth crowded cutscenes at ×2 and ×4** (B195 cutscene-smooth, 2c1dfd09; build 114). Your report kino02
     ("some framiness sometimes on some of these scenes").
     - Remastered at ×2 and ×4: the crusaders gathering on Mushroom Rock Ridge (kino02), the Djose Highroad (djyt01)
       and crowded Luca, Kilika and Mi'ihen scenes. Camera pans, characters and fades move smoothly, with no 15-25
       fps steps and no judder after a load.
     - A battle plays the same as before: the same damage and the same turn order.
     - If anything looks off, start the player with `--no-fast-paths` and compare.

195. **Aeon and Customize tutorials drawn, and skipped by default** (B196 aeon-tutorial, 779cb42c). Your report
     genk00 ("aeon skill tutorial after belgamine is blank (and we should make it skippable)").
     - Settings › Game › Story tutorials is **Skip** by default: Belgemine's aeon tutorial (Moonflow) and the
       Customize tutorial (Guadosalam) skip themselves as they open, and Belgemine's and Rikku's dialogue after them
       still plays with its voices.
     - Set it to **Show**: both tutorials draw FFXU's Aeons and Customize pages in both looks (no black screen),
       and the lower-left **Skip tutorial (End / L3)** button skips at any step.
     - Triangle › Aeons and Customize outside the tutorials use the same pages.

196. **Mirrored limbs blend smoothly on every model** (B203 retarget-snap, a2a4c731).
     - The Ipiria battle (Mi'ihen Oldroad) or any monster that flips a limb, at ×2 and ×4 in both looks: limbs move
       smoothly, with no one-frame collapse or tongue spike, and nothing steps at 30 Hz.
     - A room with high-detail field models on (Settings or `--high-detail-field-models=on`): the same.

197. **Pyreflies cost far less in crowded rooms and big deaths** (B202 smoke-cost, 83c22cae).
     - Remastered, Pyreflies on: Zanarkand Ruins (zkrn03, about 75 flies), Macalania Woods, a big fiend's death
       (Ochu) and the opening campfire: flies and their ribbons look the same as in 115 at ×1, ×2, ×4 and paused,
       and the F3 frame time is lower (zkrn03 about 3.4 ms less main-thread work).

198. **Water reflections and 3D previews right at any render scale** (B204 mirror-params, 279df5a1).
     - Remastered, Graphics › Render scale 50% with FSR 1, then 100%, at 16:9 and 21:9: Luca or Kilika water
       reflections line up with the scenery and stay sharp, with no offset, stretch or blur band.
     - The results-screen spoils models, the battle portraits, the party picker and the loading-screen showcase look
       as in 116 at both scales.

199. **Sleeves, skirts and coats move with the body in FFXU's cameras** (B194 hd-sleeves, 2543274f). Your report
     kino07 ("Yuna's sleeves are out").
     - Mushroom Rock Road (kino07) or Bevelle (bvyt09), Remastered, high-detail field models on, Third and Free
       camera: Yuna's sleeves and skirt, Kimahri's mane and loincloth, Lulu's skirt and Auron's coat hang and swing
       with the body, never sticking out stiffly or through the body, at ×1, ×2 and ×4 and after pausing.
     - Switch between Game and Third camera so characters leave and re-enter the game's view: no pop.
     - F7 to Classic in the Game camera: cloth as in 116.

200. **3D previews whole in wide rooms; pyreflies still when paused** (B207 small-leftovers, 935ef8be).
     - Win a battle in a wide (21:9) 2D room on Remastered: the results screen's 3D spoils and portraits, and the
       party picker's models, show whole, with no edge cut off.
     - Pause with pyreflies rising (a big fiend's death), then press F7, resize the window, move the Free camera and
       change ×1/×2/×4: the flies stay put and redraw correctly after each change.

201. **Faster boot and room loads** (B206 load-stalls, 90e4d43e).
     - Start FFXU: no half-second freeze before the title screen.
     - Load or walk into heavy rooms (Bevelle bvyt09, Mushroom Rock Road kino07, Kilika, Calm Lands): room changes
       and cutscene starts freeze about half as long as in 117, with no multi-second stalls.
     - Textures, cloth, menus (Esc, Triangle, save screens, the sphere grid, blitzball, tutorials) and the dream
       filter look and work as in 117 in both looks. If anything differs, try it with `--no-fast-load` and note
       which one is wrong.

202. **Faster room loads with cloth characters** (B209 load-prefetch, ea34f292).
     - Walk into or load Bevelle bvyt09, Mushroom Rock Road kino07 and Mt. Gagazet mtgz00: each room change
       freezes about a third shorter than in 119.
     - Go through several room changes, open the Esc and Triangle menus and fight a battle: cloth, menus and music
       are unchanged. If anything differs, try `--no-fast-load` (turns every load fix off) and note which is wrong.

203. **Cloth hangs like the game's in the Third and Free cameras** (B208 cloth-drape, 9b5860db).
     - In Mushroom Rock Road (kino07) and Bevelle (bvyt09), switch to the Third or Free camera: Yuna's sleeves and
       skirt and Lulu's dress and braids hang and swing like the game's own cloth, not looser.
     - Cut to a cutscene and re-enter a room: no freeze while the cloth settles (was 250-330 ms, now 4-12 ms).
     - Try Wakka in Besaid (kami01) at ×1, ×2 and ×4.

204. **Classic subtitles the same as Remastered** (B216 classic-subtitles, 5582c41a). Your request 2026-12-10.
     - In Classic, a voiced cutscene (Luca luca01, Datto) and a battle line: bold letters with a full white face
       and a thin dark stroke outside, and the same gap after the speaker's name as in Remastered.
     - Press F7 while a line is up: the subtitle does not change at all.
     - Settings › Interface › "Subtitle background" adds the soft band in Classic too.
     Result:

205. **The autosave chocobo** (B217 autosave-chocobo, a9ef42da). Your request 2026-12-03.
     - Walk into a new room so the game autosaves: a small chibi chocobo runs in the corner where "Autosaving…"
       was, fades in and out, and is gone when the save ends. Try both looks (F7) and a wide window (21:9).
     - Settings › Interface › Autosave indicator: Chocobo (default), Text (the old "Autosaving…") or Off.
     - No hitch at start-up and none on the first autosave.
     Result:

206. **Pyrefly smoke on the GPU** (B210 pyre-gpu, 4c465406). Remastered, Smoke on.
     - Kill a big fiend (e.g. the Ochu) and watch the pyreflies: the smoke should look exactly as before, the
       death should feel no slower, and the first death of a run should not hitch.
     - Walk a field room with many pyreflies (Zanarkand): same look, smooth frame rate.
     Result:

207. **Esc after switching windows** (B212 esc-movie, f3ff5ea9).
     - During a movie or a cutscene, switch to another window and back, then press Esc once: the PC menu opens on
       the first press (before, the first Esc after a focus change could open nothing).
     - With the game's window unfocused, type in another app: the game must not move or react.
     Result:

208. **The Farplane entrance and the "game stopped" page** (B220 farplane-stop, 71da58cb).
     - From your save 210, walk forward into the Farplane: the entrance scene plays to the end, you get control,
       and the way South out works (before, the game stopped here and Insert/F10/saves were dead).
     - To see the new page on purpose, start with `--stop-game-at=5`: after 5 s a full-screen page says "The game
       stopped: stopped on purpose (--stop-game-at=5)" with Load a save, Return to title, Copy report and Quit.
       Try mouse and pad on it, and F7 for both looks. F12 > Save now, Quick save and the Saves page answer
       "Saving is unavailable: the game stopped."; Esc, F10 and Insert still open and close.
     - Return to title starts the game again at the title, and Load a save starts it in that save, also when the
       welcome screen (not the command line) found your game folder.
     Result:

209. **2D room layers, cheaper** (B214 maplayers-cost, 9a31107b).
     - In a 2D room with moving layers (Besaid, Luca): layers move and fade as before.
     - Walk through a door that hides a layer and come back: the layer shows where it is now at once, not where it
       was when it was hidden.
     - On the S.S. Winno / S.S. Liki travel map: the map's layers and labels show as before.
     - Press F7 in a 2D room, twice: the layers look right in both looks and after a room change.
     Result:

210. **Aeons and Customize pages** (B211 aeon-pages, 5d475e78).
     - Triangle › Aeons on a save with several aeons: each aeon's model is drawn large with its stats, specials
       and Overdrive; L1/R1, a click or the arrows change the aeon; Status / Abilities / Attributes open by click
       or Confirm; Attributes shows each stat's sphere and count and asks the game's own "Raise … by …?".
     - Yojimbo and the Magus Sisters: the Abilities tab is grey and does nothing.
     - Triangle › Customize: grey pieces (celestial weapons, full pieces) answer "Cannot customize."; another piece
       lists its abilities with item, count, Have N and "Short"; hovering shows the Now / After compare.
     - Try F7, a 4:3 and an ultrawide window, and Japanese (known: some labels stay English there).
     Result:

211. **Own cameras in cutscenes** (B221 fp-cutscene-lag, aaa55d2c).
     - In a cutscene with many people (the Bevelle wedding hall, guad06), try First, Third and Free person: the
       scene runs as smoothly as with the game's camera.
     - Turn the view fast with the mouse in First person and in Free: nobody pops in late at the edge of the view.
     - If a scene is slow again, send a bug report while it is slow and say which camera was on screen.
     Result:

212. **Candles in the mansion's Great Hall** (B224 guad-candles, dc8b3aeb).
     - Load your Great Hall save (Remastered): each candle on the candelabra has its own small flame (18 in all),
       not one big flame over three candles. F7 (Classic) shows the same.
     - The other candle rooms (Besaid temple and huts) and the fireplaces look as before.
     Result:

213. **Cutscene skip and speed** (B215 skip-nits, 6f22d7bf).
     - Skip a scene and pick ×8 by hand while it skips: ×8 stays when the skip ends.
     - Skip a scene and click another window: since B322 (2a411c6f2) the skip runs on to the end at speed with
       no "waits" notice; your keys do nothing in the game until you click back.
     Result:
214. **Movies that lose their picture** (B223 movie-black, cd9425ff).
     - Watch the Seymour movie in Guadosalam (guad06): the picture shows to the end, not a black screen.
     - Click another window during a movie and come back: the picture is still there.
     - If a movie ever goes black, it ends by itself within about 10 seconds, or Skip FMV ends it. Please send the
       log's lines with "no picture" if that happens.
     Result:

215. **The back of Yuna's hair** (B225 hair-blend, e4bc37f1). guad06 (Guadosalam mansion's Great Hall),
     Remastered, free camera behind and above Yuna, standard and high-detail models: the hair edges should be soft,
     with no hard sawtooth points or dark gaps between the layers, and the hair no darker than before. The seam with
     hair sway on is check 217. Also
     glance at Tidus and other characters in battle: hair and card-made parts should blend, with their ground
     shadows.
     Result: owner, 2026-12-12 (build 141): hair still needs work.
     Later that day the owner's go → lane B245 `hair-rebuild` (gpt-astra; brief
     `docs/lanes/briefs/B245-hair-rebuild.md`; bug report 2026-12-12_1813_kami01).
216. **Movies with no picture, and quitting during a movie** (B226 movie-watch, 19407679e).
     - If a movie's picture is late, a dark card with the movie's name shows after about a second (never white,
       never plain black); then the picture comes and the card goes. Skip FMV and Esc work as before.
     - Quit from the pause menu during a movie a few times, also right after a refused skip: the game ends each
       time within about a second (before, it could hang at the quit).
     Result:
217. **No dark wedge in swaying hair** (B227 hair-sway-seam, 0e8d8954c). guad06 or any room, Remastered,
     high-detail models, hair sway on: from behind and above Yuna (also Tidus, Lulu, Rikku), the back of the hair
     should be one sheet with no dark triangle or wedge opening as it sways. A thin line for a frame is fine, a
     wedge is not. The hair should still visibly sway (a bit less than before on long layered hair), and the
     fringe should still move. The hair should look a touch lighter on itself (hair no longer shadows the hair);
     ground and body shadows stay.
     Result: owner, 2026-12-12 (build 141): hair still needs work.
     Later that day the owner's go → lane B245 `hair-rebuild` (gpt-astra; brief
     `docs/lanes/briefs/B245-hair-rebuild.md`; bug report 2026-12-12_1813_kami01).

218. **Wakka's and Rikku's HD hair no longer shades itself** (B230 hair-leftovers, ddf607195). Any room, Remastered,
     high-detail models on, shadows on: close up behind Wakka and Rikku, their hair should not throw dark shadow
     patches onto the hair under it (it did for the cards that move as cloth). Their clothes, sash and scarf should
     still cast shadows. Yuna's back hair stays one clean sheet.
     Result: owner, 2026-12-12 (build 141): hair still needs work.
     Later that day the owner's go → lane B245 `hair-rebuild` (gpt-astra; brief
     `docs/lanes/briefs/B245-hair-rebuild.md`; bug report 2026-12-12_1813_kami01).

219. **Frame times in bug reports; big bodies don't pop in** (B231 report-frames, 39a8a43fe). Press Insert in normal
     play or a slow scene and file a report: `report.md` should have a `## Frame times` block (main-thread work,
     render thread, GPU, time between frames, with mean/p95/p99/worst) and opening the box shouldn't hitch. In
     Third, First or Free camera, turn past a big body (the Shoopuf, Evrae, an Ochu, an aeon): it should be there
     as soon as any part of it comes into view, not pop in at the edge.
     Result:

220. **Closing the window during a movie** (B229 movie-quit, 894672da9). While a movie plays, close the window (or
     quit from the desktop): it should end within about a second, not hang. The log says `quit asked from outside
     ... refused`, then `quitting over NAME`. Outside a movie, quitting is as before.
     Result:

221. **No black window at a movie while the machine is busy** (B235 pool-black, 54aee4e6a). Load a save that opens
     with a movie, or walk into a room that starts one, ideally while the machine is busy (a build or a game
     running beside it): the movie picture (or its dark card, if the file is slow) should show at once, not a black
     window for many seconds. Room loads should feel no slower than before.
     Result:

222. **GPU time in bug reports on OpenGL** (B237 gl-frame-times, 7480ffa3e). Start the player with `-force-glcore`,
     press Insert and file a bug report: `report.md` under `## Frame times` should read `GPU: unavailable (Unity
     provides no GPU timer on Linux OpenGLCore)`, not a blank or zero. On Vulkan (the default) it shows real GPU
     numbers. Optional: on your 3440×1440 desktop, play the Great Hall (guad06) at ×1 through the proposal scene
     and the Seymour FMV in Third, First and Free camera; it should feel as smooth as the Game camera.
     Result:

223. **Cloth on people near and far** (B241 cloth-own-cameras, 15fe9582f). In the Great Hall (guad06) in Third
     person, walk past the other characters; in kino07, stand with the party at a distance. Cloth on small, far
     characters should move every frame, with no sleeve left behind when an arm swings, and look as before near
     the camera.
     Result:
224. **Cloth in Third person after the speed-up** (B243 cloth-job-state, a8d536de9). Great Hall (guad06), Third
     person, through the talk and an orbit: sleeves, hems and hair drape as before, with no pop when a character
     comes back on screen or after a room change. Third person should feel as smooth as the game camera there.
     Result:
225. **Click-to-move near people** (B244 selftest-walker, 548b2421a). In a busy room (the Great Hall, guad06, or
     Luca), click to walk past or round standing characters, and click to talk to someone with others close by.
     Walks should still arrive, never circle for seconds or give up early, and never cut through a person. Where
     someone stands right by a corner, the walk may pause about a second before going on.
     Result:
226. **Rebuilt hair: Yuna, Rikku, Kimahri** (B245 hair-rebuild, f105f6f9e; replaces 215/217/218). Developer
     save 52 (kami01), Remastered, free camera behind and above while they turn and walk: Yuna's crown should show
     no dark gap or slits, Rikku's braids should stay attached, Kimahri's mane should be one piece. In a battle
     (`--battle=34,0,0 --party=01060300020405ff`), Rikku's fringe should sit on her forehead. Toggle F7 both ways:
     Classic hair is the game's own. The first time each model loads there may be a short hitch (follow-up (a)).
     Result:
227. **Garments hang from their pins** (B247 garment-pins, 3e80a48d0). Developer save 52 (kami01), Remastered:
     walk behind Yuna (the skirt stays on the dress at the back, no dark slit, and still swings); walk towards
     Kimahri (the loincloth hangs from his sash, not dragged by his knees); Triangle › party picker (Kimahri's
     loincloth hangs from his waist). Lulu's skirt and Auron's coat should still swing. F7 Classic: as before.
     Result:
228. **World map place names** (B250 menu-polish, 05eea5e71). Your report save from 2026-12-10 23:51 (kami00,
     save 233): open the route map at 16:9, 21:9 and 4:3. Each name should sit beside its stop: Moonflow, the
     Temple, Guadosalam and Kilika Port on or touching it; Luca and Besaid slightly left. Is this how the original
     game places them?
     Result:
229. **Menu polish** (B250 menu-polish, 05eea5e71).
     - Sphere Grid (devsave 109): the stats row follows the selected character and updates when a node is
       activated; hovering an empty node, then a neighbouring stat node, changes the text at once.
     - Triangle (devsave 7): the party table's columns line up at 16:9, 21:9 and 4:3, with no hitch on first open.
     - Settings › Interface › Subtitle speaker: a party member's named line; Legacy is today's look, the other
       three put the name above the line, in both looks.
     - The first open of a menu with ▲/▶/✓ (Settings, Formation, a shop) right after loading has no hitch.
     Result:
230. **Thunder Plains colour bars** (B248 thunder-plains, 76d10cf34). Your Q-72 save, 21:9, Remastered: fight a
     few battles, then watch the first second after each return to the field, and walk past the mist at the cave
     mouth. There should be no green or purple bars.
     Result:
231. **Thunder Plains lightning** (B248). Your kami00 save 2356 at ×2 or ×4:
     - When a bolt falls and the dodge prompt shows, the game speed stays as it was. With Settings › Game ›
       "Lightning dodge at 1×" on, it drops to ×1 instead.
     - Under the minimap's place name, a "Lightning dodges" window shows: dodged, in a row, best run and bolts so
       far. The numbers go up after a dodge.
     Result:
232. **Battle and message fixes** (B248).
     - Auron's Guard lists only Auron. The original game does the same: its kernel record marks Guard as
       self-only, as it does Defend, Sentinel and Shield. Nothing to change unless you want it changed.
     - HP labels: with a tall or far monster (save 51, or your own case) at 16:9 and 21:9, the label stays inside
       the picture, and an off-screen monster gets a pin at the edge.
     - The Thunder Plains Agency counter (kami01, save 0019), both looks: one page at a time, with a blinking down
       mark while more follows and no mark on the last page.
     Result:
233. **The Farplane** (B249 farplane-look, dd52ad0e9). Your report saves from 2026-12-10:
     - 2328 (ikai06, Remastered): no pyrefly darts about inside Chappu or the other ghosts, only faint glints; the
       ghosts read as one translucent surface with no face, arms or legs showing through. Classic is unchanged.
     - 2330 (ikai06, Third camera looking out): far pyreflies are small dim points with tails and colour; near ones
       look as before.
     - 2338 (ikai01, the Jyscal scene), both looks: Jyscal is there, translucent, with the white Farplane glow.
     Result:

234. **Hair gaps** (B251 hair-gaps, 3ebea6f05). Your reports from 2026-12-13, Remastered, high-detail models on:
     - `0140_kami01_2` (Thunder Plains Agency): look at Rikku from behind. Both braids end in their red feather
       tassels, which swing with the tips (they were blunt stubs).
     - `0139_kami01`: orbit close around Kimahri. His beard is closed under the chin and the ponytail tuft stays on
       the end of the stick. These two were fixed by B247 (build 144); your reports came from build 143.
     Result:

235. **Sphere saves load at the sphere** (B254 sphere-load, c0c4400dd). Your report `0201_kami03` (saves 242/246):
     - Thunder Plains, or any area with a save sphere: enter by a far door, walk to the sphere and save. Load it from
       Esc → Saves and again from the title; both times the party stands at the sphere (it loaded at the area's
       start).
     - Then leave, come back in by the far door and quick save there. That quick save loads at the far door, not at
       the sphere.
     Result:

236. **Weapon flames** (B253 weapon-flames, ca3ce3353). Your report `0144_kami00_a` (Auron's fire "kinda look garbage"),
     Remastered, any battle where a sword is on fire (Auron's Firestrike or a Fire-elemental weapon):
     - At rest the blade burns as one flame from grip to tip, with separate tongues, an orange body and red tips (it
       was four separate cones).
     - Swing it (Overdrive or attack): the flame follows the blade, no white wedge or puff at either end.
     - F7 to Classic and back mid-battle: Classic shows the game's own sprites.
     Result:
237. **Hair has no hitch as it appears** (B246 hair-cold-prep, 2de672617). Devsave 52, Remastered, F12 high-detail
     field models on. Load kami01, press F7 to Classic and back twice, then start a battle (34):
     - No hitch as Yuna's, Rikku's and Lulu's hair appears or on each F7; at most a one-frame swap from plain hair.
     - Garments still hang from their pins; no cloth flicker on the plain meshes.
     Result:
238. **Party picker gear and aeon previews** (B252 menu-models, e1b214e41). Your reports `0142_kami04` and
     `0147_kami00_a`. Developer save 109 (or any save with all seven), both looks: Esc → Status:
     - Tidus holds his sword level from his hand; Auron's sword rests on his shoulder; Yuna's staff is upright.
     - Rikku's claw is on her forearm, both arms whole; her blue ribbons fall behind her back and hip.
     - Aeons page: each aeon fills its picture and idles. In a battle, no window label covers the camera bar.
     Result:
239. **Chest toasts and fast message skip after the hook fix** (B255 hook-census, 3ef4ac5b5). Remastered, Message
     skip = Fast:
     - Developer save 6: open the chest on Besaid beach; the pickup toast shows once, the game's own box stays hidden.
     - Developer save 27, walk to Luca (map 77) and talk to the person with a two-line talk, pressing confirm fast:
       line 2 must not close on the same burst of presses.
     Result:
240. **Place names in your language, sphere grid status hint** (B256 ui-followups, a79e4ee53).
     - Settings › Text language "Game default", developer save 51 (Thunder Plains): the place-name pill reads
       "Thunder Plains - South" in English, not Japanese. With Japanese text it reads 雷平原・南部.
     - Developer save 109, open the Sphere Grid in a 4:3 window: the "[V]: Display Status" box sits below the stats
       row, not over it. Try 16:9 and 21:9 too.
     Result:

241. **High-detail garments and hair load without a hitch** (B258 detail-load, a46b35712). Devsave 52,
     Remastered, F12 high-detail models on: Yuna's dress and Kimahri's loincloth hang as before; press F7 a few
     times and each switch is smooth. Devsave 109, Triangle › Party: the first open shows high-detail hair at once
     with no stutter.
     Result:

242. **Party picker keeps gear on screen** (B260 picker-framing, 95ee80cb9). Devsave 109, Triangle › Status, both looks,
     at 4:3, 16:9 and 21:9: Tidus's and Auron's swords stay on screen; edge members turn toward the party (Tidus up
     to 66-72°, side-on); middle members look as before. Does the turn read well? At 4:3 his arm and sword overlap
     Wakka's card: acceptable, or shrink him instead?
     Result:
243. **Menus open without a first-open hitch; rename page** (B263 ui-leftovers, 994a0fc20). Any save, a non-English
     language (German or Spanish): open Items and Abilities for the first time; no pause, text drawn at once.
     Esc › Rename characters at 16:9 and 4:3: each subtitle sits on its name's line. Also (B269, da84725b2): open a
     menu in the first seconds after boot and right after a language switch: no pause, no text popping in.
     Result:
244. **Farplane ghosts and far pyreflies** (B262 farplane-polish, c98c9eabb). Reach the Farplane (ikai06), Remastered:
     look at a faded ghost close up and far away; its edges have no dark specks. Far pyreflies look as warm as in
     Classic (B269 da84725b2 warmed them a little more).
     Result:
245. **The "game stopped" screen fits at 16:9** (B266 stop-screen, 856c6e67e). If the game stops again (e.g. the
     Anima crash before B265 lands), at a normal 16:9 window: a short headline, the report scrolls, every button is
     visible and reachable by keys, pad and mouse; Copy report copies the full text.
     Result:
246. **Anima's overdrive no longer stops the game** (B265 anima-crash, 62d05ebad). Load your save from the crash
     (ffx_284, Macalania Temple, by Seymour's door) and fight Seymour until Anima uses Oblivion, in both looks (F7):
     the battle goes on, no "game stopped" screen. If the player log has a line starting `crt_math:`, send it.
     Known separate risk until B278 lands: the window can close when a third party member falls to Anima's attacks
     in Remastered; the Ragdolls setting off (or Classic) avoids it.
     Result:
247. **Interface scale from 30% to 400%** (B273 ui-scale, dd79bbcb6). Settings › Interface › Interface scale, any
     landscape window: 100% looks smaller than build 150; dragging the slider moves the value and the size
     changes on release; Left/Right, the pad and the wheel step 5% below 100%, then 10%, then 25%. Above 162% the
     label reads "400% (fits at 162%)" and the Esc menu, battle and dialogue stay on screen; at 30% all is tiny
     but drawn. Say if 400% should really be bigger than 162% on your 3440×1440 (a design change).
     Result:
248. **Recorded spheres play clean** (B275 sphere-playback, 0ea467332). In build 156 or later, play Jyscal's sphere
     (Guadosalam) and the Macalania sphere at ×2 in Remastered and in Classic: the water sheet stays whole with no
     dark flickering blocks. Lightning flashes are the game's own.
     Result:
249. **Macalania cloister skip on the way out** (B268 macalania-cloister, 855628a6b). Your save 290 (after
     Seymour), or any save inside the Cloister of Trials at story 1542-1549: the skip offer shows; take the prize
     ("Prize taken: Luck Sphere · Trial skipped", one Luck Sphere added). You arrive in the Great Hall, not the
     antechamber; walk down to the trigger and the escape scene plays as normal. On a save from the way in (before
     the trial) no offer shows.
     Result:
250. **Ronso Rage marks** (B270 ronso-hint, 0affc37b1). Devsave 45, battle 30,0,4 with Kimahri in the party: each
     enemy that can teach Kimahri a Rage he lacks shows a small teal medallion over its head that follows it.
     Lancet one: he learns it and both marks vanish (both teach the same Rage). Devsave 7 (before Kimahri): no
     marks. Try 4:3, 21:9 and Interface scale small and large; the mod can be turned off under Mods. Say if marks
     should hide while Kimahri is KO'd or in reserve.
     Result:
251. **Sound keeps playing through loads** (B279 load-audio, 798bd7982). Remastered at ×1 and ×2: walk into a new
     room (or jump to Mi'ihen or Kilika), win a battle through the results back to the field, and load a save from
     the title and from free control. Music and ambience play straight through every loading screen and
     transition, with no cut-out and no stutter at battle start. Esc and minimize (with "Pause while minimized")
     still pause and resume sound.
     Result:
252. **Speaker names on their own line** (B274 speaker-names, e68017f18). Subtitles style Tinted: the blitzball
     locker room (team cheer), Barthello's scene (mcfr01) and Jecht's sphere (stbv01): each speaker's name sits on
     its own line above the words like party members', in German too; Legacy keeps names inline. Known: lines with
     a word before or after the name in DE/CH/KR are not split yet.
     Result:
253. **Bars in the Triangle party table** (B277 party-bars, 8757ac933). Open the Triangle menu with full, hurt and
     reserve members, both looks, 16:9/21:9/4:3: thin HP, MP and S.Lv bars sit under the numbers without touching
     the digits; full reads full, 0 reads empty. Below 50% HP the bar goes orange, at 25% red-orange, KO empty. Use
     a Potion from the menu: the bar moves at once. Formation rows show the same bars. S.Lv bars match the Status
     screen's Next AP.
     Result:
254. **Always-on Sensor** (B281 always-sensor, 6c7029141). Settings › Game: "Sensor: Off / Always on" below AP
     share, default Off. In a battle without a Sensor weapon, aim at a fiend (no HP box), then switch it on from
     the Esc menu and aim again: HP, weaknesses and statuses show at once. Fiends that hide from Sensor stay hidden
     until Scanned. `--always-sensor` greys the row and doesn't change your saved choice.
     Result:
255. **Weapon fire stays on the blade** (B276 flame-stick, 35e3d714e). Any battle with Firestrike or another weapon
     fire, at ×1, ×1.5 and ×2: on Auron's and Tidus's swords the fire sits grip to tip and trails a little, the same
     at every speed, with no jumps on small movements. Lulu's doll fire stays on the doll. F7 twice: the fire is back
     on the weapons at once.
     Result:
256. **Statuses while aiming** (B272 battle-info, 4f5896f9c). Any battle: put Protect, Shell, Haste or a NulBlaze-type
     ward on the party (or a break or poison on an enemy), open a spell or item target list and move over party
     members and enemies: coloured tags beside each target row and full pills in the box above the menu, both looks,
     with or without Sensor.
     Result:
257. **Enemy Overdrive gauge** (B272 battle-info). Seymour's battle (Anima) or an aeon duel: the enemy's Overdrive
     gauge shows top left (or in the encounters mod's window when that mod is on, never both) and in the aim box.
     Ordinary fights show no enemy gauge.
     Result:
258. **Encounters mod HP bars stay on screen** (B272 battle-info). Turn on the bundled encounters mod (Settings ›
     Mods), fight with Sensor or Scan: bars over enemies on screen only; they vanish at once when the camera turns
     to the party or an enemy goes off screen or hides. Known: weapons on the reserve switch portraits not fixed
     yet (B284).
     Result:
259. **Subtitle size** (B282 subtitle-scale). Open Settings › Interface › Subtitle size during a cutscene, a
     battle line and a movie with subtitles: step it 50%-200% with Left/Right, the wheel or the pad, and Reset (or
     Enter) back to 100%. Subtitles, speaker names and the subtitle band should resize at once, grow upward from
     the bottom, and stay clear of the party panel and the Skip FMV button; menus, boxed dialogue, choices and the
     HUD stay the same size. At a large Interface scale the row shows "(fits at N%)" when it can't grow further.
     Start with `--subtitle-scale=150` to see the row greyed. Since B322 (2a411c6f2) the default is 140%, and a
     saved 100% moves to 140% once; set 100% again after that and it stays.
     Result:
260. **Party picker HP colours, greyed command-line rows** (B285 small-followups). Triangle › Status (or Items ›
     Use) with one member under 50% HP and one at or under 25%, in Remastered and Classic (F7): orange, then a
     deeper red-orange; 50% or more stays green/white; a KO'd member is salmon. Launch with `--ap-share=on` (or
     `--smooth-hands=on`) and open Esc › Settings: the pinned row reads `(command line)`, is greyed like Sensor
     under `--always-sensor`, stays greyed after F7 and back, and doesn't change your saved setting.
     Result:
261. **No crash when party members fall to Anima** (B278 ragdoll-crash, 0c6667299). Your save 284 (Seymour,
     Remastered, ×4): play the battle to the end. No crash, above all when a second member is KO'd shortly after the
     first. KO'd fighters fall limp, lie on the floor, get pushed, and stand up when revived. Once more at ×1, and
     once with F7 to Classic and back while someone lies KO'd. The Ragdolls workaround in 155's notes is no longer
     needed.
     Result:
262. **Weapons on the reserve switch portraits** (B284 reserve-weapons, be462c586). Start a battle with someone in
     reserve and open the Change list: every reserve portrait holds its weapon, both looks, also after F7. Swap
     someone out, wait a turn, open the list: they hold theirs too. Change a reserve member's weapon between
     battles: the new one shows. Win or flee, start another battle: still right, nothing doubled.
     Result:
263. **Loading screen clears when the game stops** (B287 load-followups, a065dc3c8). Quit to title (or let a load
     fail) while a loading screen is up: the loading screen and its lowered sound go away at once, not after the
     load's time limit.
     Result:

264. **Summon effects hold steady** (B271 summon-looks, 2349abd0c). Summon Shiva: the cold air at her feet no longer
     flickers, and the ice shards and her face look right (not reproduced on our head). Summon Anima from the
     overhead arrival camera: is the dark smudge or junk on the floor tiles still there? (Not checked at that camera.)
     Result:
265. **Interface scale slider** (B280 ui-scale-2, 67ee16c87). Settings › Interface › Interface scale: drag the
     slider (the menu resizes when you pause or let go, never jumps), Esc mid-drag keeps the stop you were on;
     Left/Right, pad and wheel step once. Top 162% (121% portrait), floor 27% at 1080p, 14% at 4K: is it readable?
     **Question:** should Enter or the pad's South on Interface scale / Subtitle size reset them to 100%, or do nothing?
     Result:
266. **Auto Tech Copy in blitzball** (B283 blitz-techcopy, b25a6206e). At half-time Set Mark an opponent with a
     technique your swimmer lacks, turn on Settings › Game › Blitzball › Auto Tech Copy (or `--blitz-auto-techcopy`).
     When the "Techcopy!" banner slides in, FFXU presses Confirm in its second half; you see "learns"/"failed" and a
     toast. Try ×1 and ×4; with it Off nothing is pressed for you.
     Result:
267. **Capture helper mod** (B291 capture-helper, e0fe98e15). Settings › Mods: turn on "capture-helper". Equip a
     Capture weapon and fight arena fiends (Besaid piranhas will do): each fiend not yet at its cap shows
     "Captured n/10" above it; capture one and its count goes up. No Capture weapon in the party: no labels. Bosses
     never get one. Also: a mod window with a long bar label (Encounters on Gold Element) keeps a gap before the
     numbers.
     Result:
268. **Monster Arena screens** (B289 arena-ui, ca13c078a). On a save with the Arena open (Calm Lands `nagi07` or the
     airship), both looks: Triangle › Help first (it shares the arena's screen): text shows, pages, closes. At the
     Arena Keeper: Weapon Shop and Item Shop still work; "Fight monsters." shows Area Select (areas + Area/Species
     Conquest + Original), fiend lists with x/10, dimmed 0/10 rows, fees and paging that match your save. Confirm a
     0/10 fiend (notice closes), then a caught one (fee + gil Yes/No; cancel once, then Yes starts the fight and takes
     the gil). Mouse: first click focuses, second confirms, hover never moves the cursor. Esc, F7 and alt-tab while
     in the lists leave no stuck keys.
     Result:
269. **Macalania cloister skip after Seymour** (B301 cloister-shiva, 1a4a3cd98). From a save before the Seymour fight
     in Macalania Temple: win, name Shiva, walk out into the Cloister of Trials. The skip offer shows at the entrance
     and again after the ice bridge breaks, and never on the way in before Seymour. "Skip it + Destruction Sphere"
     gives the prize once and lands at the top of the Great Hall stairs with the Guado escape scene ready.
     Result:
270. **No HP labels over non-targets** (B292 battle-bars, 16bd2c343). With the Encounters mod on, in Remastered and
     again after F7: Oasis: nothing labelled over Tidus or the party, the fiend keeps its label once revealed. Airship
     deck, Evrae: only Evrae has an HP label (not Cid or the Magic Urn). Evrae Altana: it and both Gate Locks have
     labels, the Magic Urn none. Bevelle: the Warrior Monks have labels; the rifles have none and no Overdrive gauge.
     Result:
271. **Triangle headers and Overdrive keys** (B293 menu-lines, d824631ee). Triangle pages on a wide window: header
     tabs stay on one line. Overdrive › Set Mode with a member who knows only some modes: Down twice quickly then
     Enter sets the lit mode. Party picker with a short last row: the row sits centred, Down from above goes to the
     card below or the nearest one. Small Interface scale: tabs stay inside the screen, long names end in "…".
     Result:
272. **Flora out of wrong places** (B295 flora-wrong-places, 4a9323e6d). Remastered: Oasis (bika00) dunes stay
     sand-coloured, no moss; palms and pond plants still there. Via Purifico (bvyt10): no sea grass, kelp or coral in
     the flooded tunnels, and nothing green covers the camera in the entry cutscene. Besaid, Kilika woods, Mi'ihen,
     Macalania forest: flora as before. Gagazet's underwater cave (mtgz06) keeps its sea plants (the game reads it as
     open to the wind); say if you'd rather it were bare (a "no sky" rule would also strip some open-water rooms).
     Result:
273. **Message pages at ×2** (B294 dialogue-pages, 15bab781f). At ×2, talk to someone with a long message: each page stays until
     you press Confirm, once per page, and the box closes only after the last page. A voiced chat at ×2: since B582
     each line ends with its voice (half its ×1 time) and needs no press (check 520). The cutscene skip in a voiced
     scene still runs as fast as before.
     Result:

274. **Mod actions: Grant AP** (B290 mod-actions, 5db202f89). Load a save, open Esc › Mods (or F10 › Settings ›
     Mods › Mod actions) and pick Grant AP › Tidus: AP for the next S.Lv. With "Allow cheat mods" off it is refused
     and names the setting. Turn on F10 › Settings › Mods › Allow cheat mods and run it again: the toast shows
     S.Lv n → n+1 and Status shows the new S.Lv. Type in the filter (Tab or pad Y); Esc leaves the filter first,
     then the page.
     Result:

275. **Primers and the minimap** (B297 minimap-fixes, 12f893c9b). In Bikanel (bika02) the Al Bhed primer shows as a
     pink book on the minimap and the room map; take it and it stays gone after you leave and come back. At Home,
     use the small room's sphere and walk out: the minimap stays up, also after a battle, Esc, F7 and a load.
     Result:

276. **Bahamut's wheel, azit04 walls, Jecht** (B298 model-looks, 4f8cd05c6). On the aeon page or a summon card,
     Bahamut's wheel is on his back, not at his feet; the other aeons look as before. In Remastered, in the Al Bhed
     home room where Kimahri says "Yuna!" (azit04), the walls above the door and at the upper left are drawn, with
     no flat navy area; Classic looks as before. In the Zanarkand dream scene before the throne (znkd03), Jecht's
     whole body shows while he fades (no developer save reaches it). When a faded character passes behind another
     character, the front character's hair still looks right.
     Result:

277. **Oasis reflections, Bevelle falls spray, summons** (B296 water-looks, 0e6aab77f). (1) Oasis (bika00),
     Remastered: the palms' upside-down reflection shows in the pool once, with no second, shifted copy; F7 to
     Classic looks as before. (2) Bevelle falls (bvyt00 at 1×, bvyt10 at 2×), both looks: the white spray where the
     falls meet the water stays on screen and moves smoothly, with no flashing every other frame. (3) Any Shiva or
     Anima summon, both looks: the effects look as before, with no stray or stretched triangles.
     Result:

278. **Blitzball set-up colours, alignment, mark table** (B299 blitz-setup-2, 35e97b718). (1) On a set-up screen
     with more players than places, only players already placed are blue; unplaced ones (Jumal, Jassu) are white.
     (2) At 70% and 100% Interface scale, the names in Positions and Set Mark sit on the LF..GL rows and the bracket
     page text sits in its bars. (3) Set Mark → Mark:: the comparison table is in the bottom-right panel, clear of the
     lists and help text, at 4:3 and 21:9. (4) Dialogue and tutorial windows outside Blitzball look as in 165.
     Result:

279. **Sphere Monitors and Triangle › Help** (B304 tutorial-machines, f9bbec1d3). (1) Walk up to a Sphere Monitor
     (Calm Lands entrance, Thunder Plains agency or Kilika Inn) in Remastered, then Classic (F7): the menu opens in
     FFXU's field-menu style with Tutorials, Fiend Info (where practice fiends exist) and Basic Terms. (2) With mouse,
     keyboard and pad: Basic Terms is a two-column grid; Battle Mode a diagram with callout cards; The CTB Window a
     tall diagram beside the text; Overdrives a diagram above the text; Elements all three paragraphs. (3) The top
     menu shows Exit, pages below it Back. (4) With "Story tutorials: Skip" on, a tutorial picked from the monitor
     plays, with the manual Skip button. (5) Leave the room, then reach a story tutorial: it is skipped as before.
     (6) Triangle › Help › Basic Terms › Overdrives: the same diagram layout. (7) Close and reopen a diagram page a
     few times: no slowdown builds up.
     Result:

280. **Status page, Monster Arena and Help keep their keys** (B306 cloister-followups, c56322770; lead fix acd5c21dd).
     (1) Triangle › Status: switch characters with L1/R1 and scroll the right column with the mouse wheel. (2) At the
     Monster Arena keeper and in Triangle › Help, move through the lists and an article with arrows and the wheel. (3)
     Close the menu, then press Tab and Left in the field: nothing hidden takes the keys from the game.
     Result:

281. **Yuna and Rikku in their FFX-2 looks** (B302 x2-models, db3211e56; needs `FFX2_Data.vbf` beside
     `FFX_Data.vbf`). (1) Esc › Settings › Graphics › Character models: set Yuna and/or Rikku to FFX-2; they swap live.
     (2) In a field room stand still, then run, and press F7 a few times: Rikku's scarf tails and Yuna's braid and
     half-skirt hang and swing without poking into the body. (3) In battle Yuna holds her FFX staff and Rikku wears her
     targe with no claw over her sleeve; CTB portraits, the Party swap list and the Triangle menu's Party Picker,
     Status and Equipment show the FFX-2 models. (4) Set both back to FFX: Rikku's claw is back in battle and nothing
     of the FFX-2 models stays.
     Result:

282. **Gear flames sit on the weapon** (B300 battle-fx-2, c29839b37). (1) Mt. Gagazet battle (or any battle) with
     Rikku holding a fire weapon, Remastered look: the flame is about claw size and burns on her claw hand, idle and
     when she attacks, never over her body. (2) Wakka's fire ball burns on the ball, not inside it; Lulu's doll has a
     small flame on the doll. (3) Press F7 for Classic: the flames sit in about the same places; swords (Tidus, Auron)
     are unchanged. (4) Thrust Kick (Bevelle, YKT-63 as the last enemy): the camera cuts to YKT-63 and the kicked
     member is gone when it cuts back, in both looks. That is the game's own behaviour; say whether FFXU should add
     its own fly-off.
     Result:

283. **Voice holds only in story talk** (B307 voice-hold-scope, 5dc23610f). (1) Since B582 no voiced line
     holds: story lines at ×2 (devsave 6, the Rikku/Blitzball talk) and field talk (Belgemine before her aeon
     tutorial) end with their voice, half their ×1 time (check 520). (2) Windows in menus and tutorial panels (the
     aeon tutorial's own boxes, Esc menus) no longer wait for any voice: one Confirm moves on at once. (3) The cutscene skip is no slower than before. Try ×2
     in a tutorial panel: it should not hang on after a sound ends.
     Result:

284. **Sphere Grid lines** (B317 grid-lines, 450aef31d). Open the Sphere Grid in both looks, once over a bright room.
     (1) Red lock lines and links not yet travelled read clearly at the default zoom and at Fit. (2) Zoom in on a
     curved, glowing travelled path: a smooth curve, no notches or gaps where lines meet, no spikes on sharp turns.
     (3) Drag the grid and scroll to zoom while dragging: it zooms where you point and doesn't snap back. (4) Point
     at, or move the cursor onto, an activated node: the card and the footer show which characters unlocked it. At
     Fit, no floating card covers the overview.
     Result:

285. **Rikku's hanging braids** (B305 hanging-braids, 2c6a90b05). Remastered, in azit04 (HD Rikku): (1) standing,
     her braids keep their own shape; (2) where she lies down or hangs upside down, they fall towards the ground,
     with no loops over her head. (3) In battle, Yuna's ties and Kimahri's mane look as before, also in close-ups.
     (4) Classic is unchanged.
     Result:

286. **Smooth battle results** (B314 results-smooth, dd7ec0e6b). Win a battle where members join the results list,
     both looks: (1) rows open and close smoothly, with no letters sliced while a row grows; (2) with full held gear,
     the amber "gear full" banner opens to its full readable height, and entering or leaving the gear exchange
     cross-fades the left side without squeezed columns or clipped 3D spoils; (3) closing early fades out without a
     brighter flash; (4) at ×2/×4 the screen animates at normal speed.
     Result:

287. **Speed buttons, ×3, ×12 and ×16** (B318 speed-16x, 28c8ff3da). (1) Settings › Game: click and mouse-wheel the
     ten speed buttons (¼× to 16×) at normal and large Interface scale, both looks; step with `[` `]`. (2) Try ×3, ×12
     and ×16 in the field, a battle and a cutscene: sound keeps pitch, nothing stalls. (3) The cutscene skip still
     runs at ×8.
     Result:

288. **Intro skip hint** (B323 intro-skip-hint, 16dae2651). Set Settings › Skip intro Off and relaunch (also after a
     Game Over or a soft reset). During the start-up notice, the logos, the campfire opening and an FMV, press a key,
     pad button or mouse click that doesn't skip: a hint at the bottom right names the real skip input (keyboard or
     pad glyph), clear of subtitles and the Skip FMV button; pressing again refreshes it. Both looks and a large
     Interface scale. Then press skip: the phase ends, and none of the presses reach the Title menu.
     Result:

289. **Overkill in the Sensor box and Scan** (B319 sensor-overkill, 4e72b12e0). In battle, both looks: aim at a fiend
     without Sensor (no box, no overkill line), then with Sensor or after Scan: the box above the commands starts with
     `Overkill <n>` (the damage one blow must reach), and Scan's popup shows `OVERKILL <n>` beside STR and MAG. Move
     the aim between two fiends: the box keeps its width. A boss with a five-digit threshold fits on one line.
     Result:

290. **Yunalesca's eyes and tongue** (B325 yunalesca-eyes, 2d54b9469). Fight Yunalesca (`dome06`) through her third
     form in both looks at ×1 and ×4: both glowing green eyes fill her sockets (no floor or pillars seen through
     them) and her tongue sits in her mouth.
     Result:


292. **FFX-2 Yuna and Rikku at low HP** (B316 x2-low-hp, 19640b006). Turn on the FFX-2 models (Settings › Graphics ›
     Character models), start a battle and drop both below 50% HP: in their kneel and W-sit, hips, legs, Yuna's
     half-skirt and Rikku's shorts stay joined and grounded, and move smoothly. Check attacks, KO, Stone and victory
     too, and an HD field room. Known: Yuna's braid still falls forward over her chest in the deep kneel.
     Result:

293. **Airship destination list in English** (B329 airship-list-language, a7d696834). With Text language on "the game's
     default" (English), talk to Cid on the airship bridge in both looks: the NavMap buttons read List / Input /
     Search and the destination rows are English. Switch Text language to French or Japanese (restart): their own
     words show. Item icons and help pictures follow the language too.
     Result:

294. **Boss bars after your feedback** (B320 boss-bars, f2f3749f0). Comparison beside the ffx-bossbars mod's shots:
     http://x-boss:10435/ffxu/boss-bars/index.html. In a boss fight (Yunalesca, Seymour Flux, Geneaux), check: heavy
     name and gold/crimson subtitle, both "A" crossbars solid, the orange chip stays inside the bar after a hit,
     fiend plates in Cinzel/Barlow on the Ink plate, the empty track is blurred glass, both looks. Settings › Mods ›
     boss-bars › HP visibility: "only with Sensor/Scan" hides HP until revealed. Open questions in the gallery's
     last section: tier colours (green/amber/red) instead of theme colours by default? The mod's size and place
     (left edge, ~70% wide) instead of ours (centred, ~50%)?
     Result:

295. **Zombie, Berserk and Curse pulse on the character** (B326 zombie-pulse, e9e5d87e2). In a battle in both looks, at
     ×1 and ×2/×4: Zombie (Yunalesca's Hellbiter or the Zanarkand Dome Fallen Monks) pulses the whole character
     green (body, face, hair, cloth, weapon, and the turn-order portrait); Berserk (Spectral Keeper) red; Curse dark.
     With Zombie and Berserk at once it alternates red and green, as the game does. Cured or after the battle, the
     colour goes back to normal. Spells that shade an enemy (e.g. a Flan casting Water) brighten it, then return.
     Result:

296. **Overkill and Sensor for Lua mods** (B328 lua-overkill, 1c47e877d; Mod API 15). Put a small `api = 15` mod in
     your mods folder that logs, for each enemy in `ffxu.state.enemies`, `e.overkill_threshold`,
     `e.raw_overkill_threshold`, `e.overkill_left` and `e.scanned`, plus `ffxu.state.sensor` and
     `ffxu.state.no_overkill` (see `docs/modding.md`, API 15). In a battle without Sensor the `raw_*` values show and
     the plain ones are empty (nil); with Sensor, or after Scan, both show; `no_overkill` is true only in a battle
     where the game allows no overkill (the threshold then reads 0). The boss-bars mod looks as in 177.
     Result:

297. **Cid's tears** (B324 cid-tears, 216ca7e58). Load your save 470 (Calm Lands side, before the scene) and play
     into the Airship Bridge scene where Cid talks with Yuna, at ×1 and ×2, in both looks (F7): Cid's eyes and brows
     should show him crying as in the original game. Rikku and Tidus blink cleanly in both looks. The high-detail
     field models (Settings › Graphics) keep their own smooth blinks and don't get the crying face (a follow-up).
     Result:

298. **Flickering lights at normal speed** (B331 light-flicker-1x, 37fa82394). At ×4 with Settings › Game ›
     "Flickering lights at normal speed" on, in both looks: Gagazet's submerged passage (`mtgz07`), the Port Kilika dock
     (`ptkl10`), the Besaid Crusaders' lodge (`bsvr03`) and Seymour's banquet room (`guad06`). The pulsing crystal
     lights, torches, lantern pools and candelabra glows run at ×1 like the fire does, while water ripples, bubbles,
     NPCs and Save Spheres stay at ×4; no double draws or frame drops. Turn the setting off and the lights go back to ×4.
     Result:

299. **Spectral Keeper fight: only the Keeper's bar, clean knock-backs** (B334 spectral-keeper, d740bb7db). Fight
     Spectral Keeper (`dome02`) with the `boss-bars` and `encounters` mods on, in both looks (F7): only Spectral
     Keeper's boss bar shows (no Circle A-F bars or HP labels, even after Glyph Mines join the CTB bar); Move still
     targets the glyph circles; Glyph Mines glow in both looks; heavy physical KO hits knock party ragdolls back away
     from the attacker. (The trial floor block over the battlefield is B341.)
     Result:

300. **Auto input goes on while the window is unfocused** (B332 auto-input-unfocused, 722087ebd). Start a Sphere Grid
     Move & Sweep, a cloister skip or a cutscene skip, then click another window: it runs to the end; F12 names what
     holds the input (for example `the Sphere Grid`) meanwhile. Auto Tech Copy and the logo skip go on too. Click back
     in: your own keys work at once.
     Result:

301. **Damage numbers stay about a second at every speed** (B330 damage-number-linger, ae80eab3e). A battle at ×2, ×4
     and ×8: damage numbers stay about a second, as at ×1, a new one stacking over the old; Esc holds them; they go at
     the battle's end.
     Result:

302. **Menus take each press once at ×4 and ×8** (B333 double-input-speed, 20786ae5e). At ×4 and ×8 (for example
     Gagazet's Mountain Cave, `mtgz06`), move through the battle menu with keyboard, pad, stick and mouse, then the
     field menu and the Sphere Grid (its Sphere list, L1/R1): one press moves one row or one level, none dropped or
     doubled, and holding Down repeats at the same real-time pace as at ×1.
     Result:

303. **FFX-2 hair is solid over the scene** (B336 x2-hair-see-through, 498a8ff0a). With FFX-2 Yuna and Rikku on, in
     Bevelle's Inquisition (`bvyt05`) or the Airship Bridge (`hiku08`), both looks: turn the camera round their hair
     over railings, wall trim, bright sky and other party members, and open the Party Picker. The hair stays solid with
     soft tips and never shows holes into the background.
     Result:

304. **Speaker names on their own line** (B337 speaker-names-2, 08772f6c8). Remastered, Settings › Interface ›
     Subtitle speaker set to Tinted, Badge, then Gold: in a fayth talk (`bvyt13`, or `znkd05`/`znkd07`) and the
     Gagazet cutscene (`mtgz02`), the speaker's name sits on its own styled line above the text (inline in Legacy).
     Party lines, boxed tutorials, choices and route-map labels look as before.
     Result:

305. **Boss kill and overkill play out on the bar** (B338 bossbar-kill-overkill, 42331d239). Kill and overkill a boss
     and a few fiends in Remastered and Classic: the killing damage plays out over the emptied bar and plate. Cycle
     Settings › Mods › Boss bars › Overkill style through all four looks.
     Result:

306. **Boss bars tint their glass by default** (B346 tint-glass-default, 5e803befd). In a boss fight, Remastered:
     the bar's frosted track is washed with the boss's colour without touching Settings. Settings › Mods › Boss bars ›
     Tint glass to boss off gives plain frosted glass.
     Result:

307. **`\` is one tap** (B343 ops-tap-regression, 8afa6266b). In the field: one press of `\` opens the operations
     menu, one press (or Esc, pad B, mouse back, the X) closes it; holding `\` doesn't flicker. It doesn't open over
     the Esc menu, save screens, room map, F12, name entry or a bug report; Settings › Controls shows it fixed.
     Result:

308. **Sin's fins, Gemini B and the airship in the CTB bar** (B339 sin-airship, 3b577de47). Sin's Right Fin is drawn
     upright and solid outside the airship, not inside-out; mirrored fiends such as Gemini B face left/right, not
     upside down. In every fight on the airship with Cid (Evrae, Sin's fins, Sin's head, Overdrive Sin) his CTB
     slot shows the Fahrenheit. Both looks.
     Result:

309. **FINAL FORM is soft all over** (B340 final-form-blur, 4dce11290). In a multi-form boss (Yunalesca), FINAL
     FORM behind the last form is blurred all over like the PC boss-bars reference, with no crisp front letters;
     boss subtitles keep even letter spacing. Both looks.
     Result:

310. **Mod sections and grant buttons** (grant-ap-spheres, your request; review fixes 7c242c30e). With the bundled
     grant-ap mod and cheat mods allowed: the mod actions page shows collapsible sections with inline buttons;
     grants refuse while a save is loading; clicking a button while the filter box has focus moves focus off it.
     Result:

311. **Spectral Keeper's arena is clear** (B341 keeper-battlefield, 8e5e6d4c9). Fight Spectral Keeper from the
     Zanarkand cloister in both looks: the stone cloister floor is gone; the blue spiral arena, all 6 glyph
     circles, the Glyph Mines, the boss and the party are drawn. After the fight the cloister is back, and ordinary
     2D rooms (Besaid beach, the Farplane gates) look as before, also after F7.
     Result:

312. **Movies after a load over a movie** (B347 movie-ask-stuck, 112fd255e). Load a save (or quick-load) while a
     movie is starting; then reach the next movie (the Sin fights: BMB, SIN): it plays its picture, not a name card
     that ends after 10 s. The fix covers every movie in the session, not only the next one.
     Result:

313. **Sphere grid labels and inspector** (B348 sphere-grid-labels, 479e18ed3). Open the Sphere Grid at 1920x1080
     and at an ultrawide size (panel scale 0.80) on a save with nodes unlocked by several characters, both looks: no
     loose box floats beside the character; the lower-left "Unlocked by" chips stay on one line; a hovered node shows
     one hover card; an adjacent node shows Move Here, Move & Sweep and Activate on one row, none clipped.
     Result:

314. **Battle HUD pieces keep clear of each other** (B349 hud-overlaps, 3f51b9320). In Sin (Exoray A over the command
     menu) and in Calm Lands with boss-bars, capture-helper and encounters on, both looks, 16:9 and 21:9, minimap on
     and off: Exoray A's bar is steady (no jitter); Capture sits top left clear of fiend bars and party HP with names;
     Encounters stays off the minimap.
     Result:

315. **Menu Back buttons, scroll bars and hover descriptions** (B350 menu-chrome, ada948170). In the Triangle menu and
     Config, both looks, 1280x720 or ultrawide: the lower-right "‹ Back" (and Back in the Sphere Grid toolbar) works;
     Esc › Settings, Rename and Operations have thin scroll bars with no clipped columns; hovering rows in Overdrive,
     Items, Abilities and Shop previews their description and puts it back after a click, scroll or moving off,
     without moving the game cursor.
     Result:
316. **CTB portraits of aeons and big monsters** (B353 ctb-chains, 900270f4f). In a battle with Anima (or any aeon),
     both looks: Anima's turn-order portrait shows her head and shoulders, not a tiny figure lost in her chains.
     Valefor keeps her wings, Mindy her sisters' framing, Ixion his tail; party portraits look as before.
     Result:
317. **Inside Sin runs faster at ×2 and ×4** (B351 sins-speed, 0fb5a83f5). In `sins02` (inside Sin, the corridor after
     the airship), walk around at ×2 and ×4: it runs clearly faster than ×1 (×4 about 3×, held back by the room's own
     cost). Timed mini-games (the icicles in `sins05`, Bikanel's sand clocks) still drop to ×1 with their toast.
     Result:
318. **KO'd party members float underwater; Rikku doesn't stay curled** (B345 ragdoll-float, f5d614684). In an underwater
     battle (Gagazet's Submerged Passage, `mtgz07`), let a party member be KO'd: the body drifts and tumbles slowly
     as if weightless, stays in view and comes to rest before the battle ends, instead of dropping to the floor. On
     land, Rikku KO'd from her low-HP kneel goes limp and lies out, not stuck curled in her kneel.
     Result:
319. **Music keeps playing in the Esc menu** (B356 esc-music, 2892b3817). Open Esc in Besaid Village, in a cutscene
     and in a movie: music and ambience keep playing while voices, effects and the movie pause; closing Esc keeps the
     movie's lips in sync. Settings › Audio › "Music in the Esc menu" = Pauses silences everything at once. With
     "Pause while minimized" on, minimizing with Esc open silences everything and restoring brings back only the
     music and ambience.
     Result:
320. **Holding a direction in menus scrolls and speeds up** (B359 hold-repeat, c0d30ba15). In a shop, Items,
     Settings and a battle with several enemies, at ×1 and ×4: hold Up or Down for 2 s. Repeats start after about
     200 ms, speed up after about 0.9 s and feel the same at ×1 and ×4. A single tap still moves exactly one row (at
     ×8 too, and while holding the other axis); walking on the field at ×4 is unchanged. Try Settings › Controls ›
     "Menu repeat speed" (Normal / Fast / Fastest).
     Result:
321. **Extra spheres shown in the Sphere Grid** (B358 sphere-stock, 76df6a870). Open the Sphere Grid on a late save:
     every non-basic sphere you hold (Lv. key spheres, Teleport, Friend, attribute spheres and so on) shows as a
     short chip with its count, right-aligned beside the stats, with no overlap at any size or Interface scale.
     Hover a chip for its full name; using a sphere updates or hides its chip at once. Try a non-English game
     language too.
     Result:
322. **Faster cutscene skip with a Skip cutscene button** (B344 cutscene-skip-fast, f8e39e7f8). In an in-engine
     cutscene, including multi-page unvoiced talk (Calm Lands workers), move the mouse after about 4 s and click
     "Skip cutscene" (or press Ctrl+Shift+Right): the scene runs at ×16 and pages of text advance by themselves, but
     it stops at any choice, number entry, save screen, battle or menu without answering it, and your game speed
     comes back exactly as it was.
     Result:
323. **Sin's back: water and clouds without cut-outs** (B352 sin-water, f7ecfbbf6). In `sins00` (Sin, near the
     airship; both the save-sphere camera and the overhead one after walking forward), press F7 between Remastered and
     Classic with Shadows High and Off: the water and rolling clouds match Classic, with no polygon holes or bright
     sky/airship patch. In rebuilt rooms (`kami01`, `luca04`) character shadows stay single and feet don't sink
     into the floor.
     Result:
324. **Airship Helper mod: show passwords and unlock destinations** (B355 airship-unlocks, 458da50cf). The helper is
     on from the start (check 339): only if its card on Settings › Mods says Off, switch it on. Turn on **Allow cheat
     mods** for unlocks. On the bridge, talk to Cid and open Input (Enter Password): click **Show passwords** on the
     helper at the right while typing, then unlock one or all destinations, fly to one, and quick-save and reload:
     the unlocks stay.
     Result:
325. **Settings › Mods as cards; button groups across Settings** (B357 mods-ui, df8b04e1e). Open Esc › Settings ›
     Mods: each mod is a card with a checkbox; open a card's drawer, change a setting, turn the mod off and on again
     (and after a restart): its settings come back. Esc inside an open drawer closes the drawer first. Browse every
     Settings page at Interface scale 100% and the largest: rows are button groups (including "Skip cutscene
     button", "Music in the Esc menu" and "Menu repeat speed") with nothing clipped or overlapping, by keyboard, pad
     and mouse.
     Result:
326. **Swim hint as key badges; menu hints follow your keys** (B361 swim-hint, 040e28b4f). Swim in Baaj (`bjyt02`):
     the "Z: Surface / X: Dive" hint at the bottom right is a left-aligned block of key badges (`Z` / `X`, or your
     pad's or rebound keys) with their words, a tidy margin from the corner, in both looks (F7). On the Equipment,
     Aeons, Abilities, Sphere Grid and Arena footers the keys shown are your device's, and they change at once when
     you switch between keyboard and pad or rebind a key.
     Result:
327. **Blitzball radar: a sleeping player's marker is darkened** (B362 blitz-sleep-marker, e49392a46). In a blitzball
     match, land or take a sleep tech (Nap Shot, Nap Tackle, Nap Pass, e.g. against the Al Bhed Psyches): the
     sleeping player's radar dot (or keeper square) and heading arrow darken at once in both looks (F7), still
     readable, and brighten back to full team colour as soon as he wakes.
     Result:
328. **Sinspawn Genais: bar empties on the kill, overkill shows** (recheck of report 1919, build 177 had no B338 yet).
     On the airship deck (`ssbt02`), kill Sinspawn Genais (ideally with an overkill): its boss bar drops to empty on
     the killing blow and the overkill animation plays.
     Result:

329. **Leaping Swing / Double Reaper ground effect drawn right** (B354 ground-effects, add6fbba9). In battle on Sin
     (`sins02`), let Gemini use Leaping Swing or Double Reaper and play a few turns after it ends, in both looks (F7)
     and also at 21:9, MSAA 4× and 50% render scale + FSR1: the floor lifts into textured blue slabs with a seamless
     collar, no grey polygon and no edge marks after the move. Kill an Iron Giant (or a petrified fiend): its shards
     are textured grey. Cast Water and summon Ifrit: ordinary magic and summons look as before.
     Result:
330. **Battle results: slot dots and sell value for won equipment** (B360 results-gear, 683e787ad). Win a battle that
     drops equipment without having opened a shop first: each "Equipment won" row shows the field menu's slot dots
     (`●`/`○`) and its sell value right-aligned by the owner (`9,999 G`, `10k G`, `123k G`, `1.2M G`); hovering the row
     shows the exact gil.
     Result:
331. **Blitzball diagonals: Manual A gives 45°** (B366 blitz-diagonals, bc9705d92; no product change). Your diagonals
     were the game's own Manual B mode, which steers relative to the orbiting camera. In a match, when your team has the
     ball, press Triangle (`V` on keyboard), pick Movement › Manual A, then hold Left+Down and Left+Up: the radar
     arrow and your swimmer move at 45°. The game keeps the choice for later matches. (B368 adds a mode label.)
     Result:
332. **Primer Helper mod: every save's primers, the missing ones, one-click learn** (B365 primer-scan, 184742cad). Turn on
     **Primer Helper** in Settings › Mods (and **Allow cheat mods** to learn). On a save that lacks primers, use
     the compilation sphere: the game's own list still stops at slot 199, but the **Al Bhed Primers** panel at the
     right shows the primers you have and the missing ones (Primer I..XXVI); click **Scan all my saves** and it lists
     one row a save that holds a missing primer, the fullest first (saves past 199, both autosaves and the quick
     saves included; damaged saves skipped, nothing written), with the primers the selected save holds. **Learn all primers
     from my saves** and **Learn all 26** work only while Allow cheat mods is on and say so otherwise; with every
     primer known the panel says **All 26 primers known.** Esc › Mods has the same buttons and toggles the window
     anywhere. After learning, quick-save and reload: the letters stay and Al Bhed lines read in full.
     Result:
333. **Blitzball mode label on the radar** (B368 blitz-mode-badge, 9ec42255e). In a match the radar now names the
     movement mode (`Auto`, `Manual A`, `Manual B`) in a dark pill beside it, in both looks (F7). In Manual B a faint
     wedge on the radar's rim shows which way Up steers right now (the camera's forward). Switch modes with Triangle
     (`V`) › Movement: is the label easy to read over the bright pool, and does the wedge match where Up swims?
     Result:
334. **Gagazet cave floor: no sea grass above the water** (bug 1034, B369 gagazet-trial, 00b1d5499). In the Mt. Gagazet
     caves (`mtgz06`/`mtgz07`, Wakka's ring trial room) the dry cave floor and tunnel no longer grow kelp, seagrass,
     coral or motes, in both looks (F7). Real underwater seabeds elsewhere keep their flora (Baaj `bjyt02`, Besaid
     waterfall pool `bsil03`): do they still look lush, and is the Gagazet cave floor clean?
     Result:
335. **Wakka's ring trial: the rings drawn are the game's rings** (bug 1035, B369). Measured: the drawn rings match the
     game's own ring angles to within 0.011° at ×1 and ×2. A throw that looks clear but bounces is the original
     game's rule: it checks the gap 44 frames after the throw starts (wind-up + flight), when the rings have turned
     on, and only counts the inner ring's two 60° windows. Try a few throws: does it now feel like the game?
     Result:
336. **Fog of war on the maps in Sin and Omega Ruins** (B371 map-fog, e2e8ac811). In `sins02`/`sins04` (inside
     Sin) and `omeg00`/`omeg01` (Omega Ruins) the minimap, room map and Esc map now show only ground you have walked,
     as the game's own map does (soft edge in Remastered, 40-unit cells in Classic, F7). Every other room is
     unchanged. Settings › Interface › Map › Fog of war (default On): off shows the whole map at once; does the reveal
     survive a save and reload? FFXU also hides chests, primers, exits, save spheres and NPC markers in unwalked
     cells; the game draws them through fog. Keep that, or match the game?
     Result:
337. **Mirrored monsters no longer inside out** (B372 mirrored-models, 19bcd4f63). Gemini B (Sin, `--battle=77,0,3`
     or the real fight), Sin's Right Fin and Penance's Left Arm were drawn inside out: their skinned bodies showed the
     inside faces. They now look solid like their unmirrored twins, in battle, in CTB portraits and target outlines,
     in both looks. Gemini A, Gandarewa and other monsters are unchanged. Do any other monsters look hollow?
     Result:
338. **Mod refusal messages say why first** (B370 primer-nits, d55f1b0cd). With **Allow cheat mods** off, press
     **Learn all primers from my saves** (Primer Helper) or an airship-helper button: the toast now starts with the
     reason (for example "cheat mods are off") and fits on one line; a long mod name is cut with "…" instead of the
     reason. The note under Esc › Mods shows the whole reason. Is every refusal clear?
     Result:
339. **Airship Helper is on from the start, passwords hidden** (owner request 2026-12-15, lane airship-helper-default).
     With a data folder that never saved a choice for it (or after switching the helper off and on again on Settings ›
     Mods), board the airship and open the NavMap (`hiku21`): the **Airship Destinations** window is there without
     switching anything on, and its password rows read `Pw #1` to `Pw #3`. Click **Show passwords** on it: the passwords
     appear and the button reads **Hide passwords**. Unlock still needs **Allow cheat mods**. A data folder that already
     saved "Show passwords" On keeps showing them: a saved choice beats the default.
     Result:
340. **Learnable blitz techniques in cyan; game text in the game's own colours** (B376 blitz-tech-colours, 713cfccf7).
     On a blitzball Set Mark card, a technique the player can learn from that opponent is drawn cyan; others stay
     white. Game text everywhere now uses the game's own tint table: headings yellow (were red), dimmed names grey
     (were blue), selected Pass/Shoot cyan, the red team red (was green). Al Bhed known letters stay pink. Do the
     colours look like the game's, in both looks? If the cyan on the teal water is too faint, say so (one-line change).
     Result:
341. **Status Next Page and Aeons tab switching without glitches** (B373 menu-page-glitches, e4ee87353).
     Triangle menu › Status: Next Page on a character's pages no longer flashes a bigger box for a frame. Aeons:
     switching Abilities ↔ Attributes over and over no longer closes the page or tries to raise a stat ("not enough
     items"); taps you make are sent at the game's next wait. Try both, also at ×2/×3, and L1/R1 between characters.
     Result:
342. **Yojimbo Pay and Bribe: a gil entry you can see and set** (B374 yojimbo-pay, ee6e77185).
     In battle, Yojimbo's Pay (and Bribe) now shows the amount as digits with ▲/▼ per digit, Max, Clear, Pay and Back,
     and works with mouse, keys and pad. It never confirms 0 gil (which dismisses Yojimbo): Pay is greyed at 0 and a
     key/pad Confirm at 0 is held back until released. Try Pay 1, a middle amount and Max, at ×1 and ×3, in both
     looks. Does the game take exactly the amount shown?
     Result:
343. **Doom counter and turn-counted statuses over each battler** (B375 overhead-badges, 92cc90f4d).
     In battle, Remastered shows a small "DOOM n" badge over a doomed battler (party or enemy) that ticks down each
     turn, plus badges for other statuses with a turn count; Classic shows the game's own bare pulsing Doom digits.
     The badge stays still while the battler idles and follows real moves. Try a Doom fight (e.g. Ghosts or Nagi
     Plains; bug 0030 nagi00_a said no counter showed), at ×1 and ×3, with Lua mods on and off, 16:9 and 4:3.
     Result:
344. **Mod toasts fit their row** (B379 mod-toast-fit, 165955f91).
     Every mod toast (cheats, Grant AP & Spheres, refusals, reloads) now goes one way and is cut to the toast row with
     "…" instead of running past it; the whole text stays in the Mods page note. Turn a few mods on and off, use a
     cheat with cheats off, and grant AP: does every toast fit, and is the cut in a sensible place?
     Result:
345. **Airship NavMap above the clouds; airship camera at ×1** (B380 airship-navmap, f091b059b).
     On the airship's NavMap (hiku21) the HELP bar, buttons and sidebar draw above the clouds, and at 21:9/32:9 the
     sidebar sits flush left. The airship's slow camera orbits turn at ×1 speed whatever the game speed, and after
     Cid's "here we go" at ×3 the new map comes in under a second. Open the NavMap at 16:9 and your wide size in both
     looks, and fly somewhere at ×3: does it read right, and is there a grey wedge at the right edge at 32:9?
     Result:
346. **Baaj Temple: the underwater look stays under the water** (B381 baaj-underwater, fc16a1541).
     In Baaj Temple's pool room (bjyt02) the Remastered underwater look (caustics, teal fog, motes) now stops at the
     water surface, so the dry stone platform, walls and Tidus stay dry; on OpenGL too. The bjyt08 passage's flashes
     are the game's own (Classic flashes more). Stand on the platform and swim in the pool in both looks: is the dry
     part clean, and does the surface break look right?
     Result:

347. **Battle end gear exchange: held rows fit, no hover flicker** (B386 gear-exchange, caa4be7a9).
     When a battle ends with a full gear list, the exchange screen's held column now fits its rows (scroll bar and
     "more" arrows), each held row shows its facts with inline details, hovering no longer flickers, and the 3D
     mirror models are culled behind spoils/reserve/loading. Win a battle with full equipment and swap a few
     pieces with mouse, keys and pad: do the rows fit, and does anything flicker or jump?
     Result:

348. **Sphere Grid with the mouse** (B388 sphere-grid-mouse, 9f33a6579).
     On the Sphere Grid, a locked node's inspector has an Activate button for the right Key Sphere; an empty node
     lists the spheres that can fill it; a Command button and the mouse wheel over the command panel work like the
     pad; a grouped sweep shows its stat sums and, with "Stop before a skipped node (missing sphere)" on (the
     default since B398, check 356), stops before the first node it can't pay for. Try each with the mouse only: does anything fire twice or move the canvas by itself?
     Result:

349. **Underwater look: "Off (the game's)" is the default** (underwater-default-off, 31a375433).
     Graphics › Underwater now starts at "Off (the game's)"; if your settings had the old default "On", it switches
     to Off once, and any later pick stays. Open Graphics › Underwater: does it read "Off (the game's)", and does a
     pick of yours survive a restart?
     Result:

350. **Load a save: a popup under the cursor, double-click loads** (B390 load-popup, f655f66a2).
     Title › Load, Esc › Saves and the save screen now ask in a small popup over the page (the page no longer
     grows), opened so the pointer sits on its default button. On the title screen a double-click on a save loads
     it at once; elsewhere a double-click opens the popup with Load under the pointer, so one more click loads.
     "Back" is now an [×] at the top right; Esc cancels the popup first. Quick and save-anywhere saves show bigger
     pictures, and the details show the party as a table. Does anything move under the pointer, and does the
     double-click feel right?
     Result:

351. **Party chooser: draw order, Tidus facing, FFX-2 Yuna and Rikku** (B382 party-chooser-poses, 000997405).
     In the Triangle menu's party chooser (Gagazet mtgz06 was the report) the models no longer draw over each
     other's cards, Tidus faces forward, and with FFX-2 models on, Yuna and Rikku stand in FFX idles holding their
     FFX weapons, Rikku framed like the others. Toggle FFX-2 models with the chooser open: do the poses follow?
     Result:

352. **No "Skip cutscene" button on Blitzball screens or the airship map** (B385 blitz-skip-button, b0b6987e3).
     Blitzball's half-time card, team menus and other blitz screens, the airship's destination map (NavMap) and the
     Bevelle conveyor no longer show the Skip cutscene button or take the skip chord; the story scenes around the
     Luca match still can be skipped. Play to half-time and open the airship map: is the button gone there, and still
     there in a normal cutscene?
     Result:

353. **Blitzball top scorers: half-time card and an in-match window** (B384 blitz-top-scorers, fbb218ba1).
     A bundled Lua mod (on by default, Esc › Mods) reads the game's own league / tournament goal tallies. In a Spira
     League or Yevon Cup match, a small "Top scorers" window sits at the bottom right (hidden in exhibition, the Luca
     story match and the tutorial), and the half-time card lists the current top scorers. Score a goal: does the count
     go up at once? Does the window keep clear of the radar and the score? Try both looks (F7).
     Result:

354. **Battle: Scan window X, Doom (N) chips, bug report Save/Cancel** (B387 close-buttons-doom-chip).
     The Scan window has an X that closes it with one click (also while it is still sliding in; a double-click closes
     it once and picks no command). A unit under Doom shows a "Doom (N)" chip with the count. The bug report (Insert)
     has Save and Cancel buttons. Do all three work with the mouse, and does nothing carry over to the next window?
     Result:

355. **Summon effects: Shiva's face, Anima and Yojimbo shards** (B383 summon-fx, 5bd86a2be).
     Screen-copy effects now read the frame the right way up on Vulkan and OpenGL: Shiva's face in her ice shards is
     upright, Anima's shockwave has no holes, and Yojimbo's and Anima's shards show the field cleanly. Summon Shiva,
     Anima and Yojimbo in both looks (F7): is every face upright and every shard clean, with no flicker at ×2?
     Result:

356. **Sphere Grid: "Stop before a skipped node (missing sphere)" is on by default** (B398 sphere-stop-default,
     4ed0877b3). The checkbox now starts checked; a sweep stops before the first node you can't pay for. If you
     picked Off in build 195, it moves to On once; later picks stay. Open the Sphere Grid: is the box checked, does
     the label fit, and does an Off pick survive a restart?
     Result:

357. **Minimap fog of war reveals smoothly** (B397 fog-reveal, 2239fdce0).
     In the rooms that keep fog (inside Sin: sins02, sins04; Omega Ruins: omeg00, omeg01) newly explored cells now
     fade in on the minimap and the Esc map instead of popping; a room or save load shows the fog at once. Classic
     stays instant like the game. Settings › Interface rows now read "Minimap: fog of war" and "Minimap: room
     number". Walk into fog in the Omega Ruins: does it clear smoothly, at ×1 and ×4?
     Result:

358. **Aeons page: models ready at once, one Back, every device** (B392 aeons-page-ux, 23285a30e).
     All 10 aeon models load in the background from start-up, so scrolling never shows a placeholder letter; one
     Back leaves the Aeons page from the roster or status; Yojimbo and the Magus Sisters' Abilities tab says they
     can't learn abilities; Left/Right switch tabs and L1/R1 switch aeon from every view, with pad, keyboard or mouse
     alone. Open Triangle › Aeons right after loading a save and scroll fast: any letter? Does one Back leave?
     Result:

359. **Equipment marks: sell and favourite marks, Sell Marked** (B391 equip-marks, ac19f1522). In Equip and the
     weapon shop, mark gear as "sell" ($) or "favourite" (★); marks stay with each save, favourites sort first, and
     the shop's Sell Marked sells only $-marked pieces after one confirm (never a favourite or its duplicate). Mods
     read marks through Lua API 22 (`ffxu.equip_marks`). Mark two pieces, Sell Marked, then reload: right ones gone?
     Result:

360. **Sanubia sand: no floating sand sphere, no sand flash** (B393 desert-sand, 5a27aea5c). In Sanubia Desert
     (bika03) the sand shell now surrounds the camera you see in Third, First and Free person (it hung in mid-air at
     the game's camera with half its faces missing), and the big sand clouds no longer vanish for a frame about three
     times a second. Both looks, every room with these effects. Walk Sanubia West in Third person at ×1 and ×4: any
     floating faceted sphere, any sand cloud blinking?
     Result:

361. **Baaj seagrass: no diagonal stripes** (B394 seagrass-pattern, f80b0e014). Underwater in Baaj Temple (bjyt02) the seagrass
     beds and kelp no longer show the ~30° dark/bright zebra stripes; blades vary in angle, height and green, and
     the current still sways them as one field. Land grass (Besaid, Kilika, Mi'ihen) and Classic are unchanged.
     Swim through bjyt02 in Remastered: any stripes or rows?
     Result:

362. **Blitzball Set Techs: HP and key techs under the menu, new tech grid** (B389 blitz-tech-menu, cbd57f068). On
     the team set-up Set Techs screen (halftime or before a match), Remastered shows an FFXU tech grid (learned vs set,
     HP cost, Drop Tech / Next Page) with the player's current HP, set techs and key techniques under it; Classic keeps
     the game's menu with the same HP/techs strip lined up under it. Keys, pad and mouse still work; a click on a far
     cell walks the short way round. Open Set Techs in both looks (F7): anything overlapping or a wrong count?
     Result:

363. **Click the minimap to open the room map** (minimap-mouse, c2b7711e6). Click the minimap (or its name): the
     map opens once. The Close button or a still click on the dimmed room closes it; a drag there still orbits. A
     click in the square's corner beside the circle walks (click-to-move) and leaves the map shut; with F12's
     launcher or the operations menu up, a minimap click does nothing. Anything open twice, stuck, or a walk you
     didn't ask for?
     Result:

364. **Primer Helper scans all your saves without stopping** (B396 primer-scan-budget, ec66eda72). Esc › Mods: turn
     Primer Helper on, then "Scan all my saves". The scan should finish (a toast says how many) and the mod stay on,
     even with many saves; the game should not hitch while it runs. Then open Esc › Mods › Logs and pick Primer Helper:
     its log lines show there. Anything stopped, slow, or a toast twice?
     Result:

365. **Interface scale applies when you let go, airship list folds, 2D rooms stay sharp** (B395 small-ui-fixes,
     cabf42845). (a) Esc › Settings › Interface: drag the Interface scale slider; the menus resize once, when you let
     go of the button, not while dragging. (b) With Airship Helper on and all nine destinations found, its window
     folds to "> Airship Destinations (9/9)"; a click on the title opens it. (c) With game upscaling on, a room
     without a 3D model (a painted 2D room) stays sharp. Anything resizing mid-drag, not folding, or blurry?
     Result:

366. **Blitzball scorers mod: league/tournament top scorers and a goal editor** (blitz-scorers-cheat, 8e718cb0a,
     mod API 25). Esc › Mods › Blitz Scorers (enable it): (a) with a league or tournament under way, the table lists
     that competition's top scorers by name and team (Auto picks the active competition; League/Tournament switch
     it); (b) with cheats on, the +/− buttons change a player's goals and the table follows; with cheats off they
     refuse with a toast. Check Auto at the Luca stadium menu with a league running. Wrong names, wrong
     competition, or goals that don't stick after a save and reload?
     Result:

367. **Settings rows say what they do** (B406 settings-descriptions, edca685ad). Esc › Settings: move through the rows
     of each page; the line under the list explains the row in plain words (68 rows; a few, like the volume sliders,
     stay blank on purpose). Audio › Movies now says it only sets the sound of replacement movies, since the game's
     own movies follow Music, Sound effects and Voice. Any line wrong, unclear or clipped at your interface scale?
     Result:

368. **Customize shows who owns each piece, what is worn, and its sell price** (B410 customize-gear-info,
     2c15f9c33). Main menu › Customize: each weapon/armour row names its owner, marks pieces being worn, and shows
     its Gil sell price (the same as the Weapon Shop's Sell); the slot card shows "Cannot be sold" for Celestial
     weapons and Brotherhood. Change equipment and come back: the marks follow. Wrong owner, missing mark or a price
     that differs from the shop?
     Result:

369. **Calm Lands grass tufts take and cast shadows** (B401 calm-lands-grass-shadows, c8ef1932a). Remastered, Calm
     Lands (nagi00) on a sunny slope: each tuft now sits in its own soft shadow, tufts inside the party's or the
     chocobo's shadow darken, and posts' shadows cross blended ground. In Mi'ihen (mihn00) the swaying plants cast
     too. Classic looks the same as before. Tufts still look pasted on, shadow acne, or a cost you can feel?
     Result:

370. **Battle UI polish** (B402 battle-ui-polish, a8d93bca7). (a) Dark Element (Cavern of the Stolen Fayth) at ×3:
     the HP plate and badges stay steady while its parts float, and still follow it when it moves. (b) Flee a
     battle with nothing gained: the empty results screen is skipped; with a level-up, items or gil it shows as
     before. (c) A boss bar (e.g. Anima at Remiem) uses the same soft glass blur as the menu background. (d) The
     CTB bar: small or dark fiends (Mimic in Omega Ruins) fill their portrait and are lit up. Note: after a steal
     the results still show and read "No items" (stolen items go straight to the bag); say if you want those
     skipped too or listed.
     Result: owner 2026-12-16, on the steal note: list them under a "STOLEN" subheading; it should look nice and
     be obvious it wasn't a drop. → B430 results-stolen. (a)-(d) not yet tried.

371. **Omega Ruins Mimics draw whole** (B419 mimic-look, ff0271832). In Omega Ruins, fight a Mimic (the four
     treasure-chest swarms): every floating chest, metal and stone piece (43-93 of them) now draws and moves around
     the glowing core, in both looks, instead of the old dark lump. Their CTB portrait shows the swarm, not "M".
     Try ×2 and ×4 too: the pieces stay with the body.
     Result:

372. **Drag the bug report box** (B409 report-drag, 0c785541f). Open the bug report (its key), then drag the box
     by its title row, its note or an empty part of the panel: it follows the mouse 1:1 and stays on screen. A click
     in the text field or on a button never starts a drag, and typing still works after a drag. The dim behind it
     fades while dragging and stays light after a move; the box opens in the same place next time. Try a window
     resize or another UI scale with it moved.
     Result:

373. **Save details list the whole party** (B420 save-party-all, 1ec81b992). Open a save list (Esc › Saves, the Save
     game screen, or Load) and pick a late save (e.g. 638 in the Classic book, Gagazet): the details table lists
     every character who has joined, the front line first, a thin rule, then the reserve; aeons never. An early
     save lists only who had joined then. Try 85% and 150% UI scale, and a 21:9 window.
     Result:

374. **Ticks/s on the FPS card** (B408 fps-ticks, 65356e976). Press `-` for the FPS card: two tabs, FPS and TK/S.
     TK/S shows the game's own ticks per second against what the speed asks (30 at ×1, 60 at ×2): green bars when
     it keeps up, amber or red when it falls behind. Click the graph to swap rate and time (`144 FPS` ↔ `6.9 MS`,
     `30 TK/S` ↔ `33 MS/TK`); clicks on the tabs or graph never reach the game. Try ×2 and ×4, a pause (bars stay
     green) and a room load (reads red for a moment).
     Result:

375. **Save editor mod** (B416 save-editor-1, f9daf1332). Settings › Mods › Allow cheat mods on, then Esc › Mods ›
     Save Editor: change who is in the party (join, front line, reserve; the Triangle menu follows at once), unlock
     or lock Kimahri's Ronso Rages (the two starting ones stay), and set or reset the Omega Ruins chests and the
     12-chest minigame. Save, reload: the changes stay. In battle it refuses ("not in battle"); with cheats off its
     sections fold and grey out.
     Result:

376. **Quit to the start screen and menu polish** (B418 pause-menu-polish, 47785e1b0). Esc › Quit…: "Quit to Start
     Screen" returns to the title from the field, a battle or a cutscene; greyed with a reason when it can't (game
     paused with Start: "Resume the game first"; already quitting; save or load under way; at the start screen).
     Move & Sweep: menus that hold ×1 (config, shops, name entry, save/load, Triangle) give the speed back on close,
     and the sphere grid no longer drops to ×1 for a moment.
     Result:

377. **Blitzball scorers card on Assign Positions** (B413 blitz-setup-scorers, 88dadef9d). Before a match, open
     Assign Positions: the Top Scorers card sits below the game's Positions list, never over it, at UI sizes
     85/100/150% and at 16:9 and 4:3.
     Result:

378. **Loading screens show aeons and party** (B414 loading-showcase-models, db71ffeb5). Load a save or change
     rooms a few times: besides gear, the loading screen shows aeons and party members, each in a random battle
     pose; nothing extra loads. Party menus (Triangle) open their models at once. `--no-party-preload` turns that off.
     Result:

379. **Primer guide** (B399 primer-guide, 368f05101). Primer Helper window: every primer listed by region in the
     game's place names, missing ones in their own sections. The same guide in the airship destinations (NavMap).
     Result:

380. **Mix tracker mod** (B421 mix-tracker, 54105dcbf). Make a few Mixes with Rikku: the window (`K` shows it, `O`
     folds, `I` switches tab, draggable) learns which two items gave which Mix. With Allow cheat mods on it shows all
     64 Mixes by tier and the best ones you can make now.
     Result:

381. **Foliage after battle** (B427 foliage-after-battle, bda7544ac). Remastered, a grassy room (Besaid, Kilika,
     Calm Lands): win or flee a battle; grass, flora and moss are there at once, no pop-in.
     Result:

382. **Move & Sweep never re-asks "Confirm Move?"** (B417 sweep-midway-confirm, 0ddd23be5). Sphere Grid, Move &
     Sweep a long route at ×1, ×2 and ×4: one confirm, no second "Confirm Move?" partway. A route the game refuses
     ends once, with one notice, back in Browse.
     Result:

383. **Grant spheres** (B415 grant-spheres, 6a3560fad). Allow cheat mods on, Esc › Mods › Grant AP & Spheres: grant
     1 or 99 of each sphere (Warp, Teleport, Friend, magic spheres and the rest), names in your language; the items
     appear in the inventory. With cheats off the section is folded and greyed.
     Result:

384. **Battle UI small fixes** (B424 battle-ui-small, a4f0683e7). In battle at UI 85%, 100% and 150%, 16:9 and 4:3:
     long item and ability names fit and every count stays whole; status chips fill at most two rows, then "+N";
     hovering a chip or "+N" shows a tooltip that never covers the chips. Scan text opens quotes the right way
     (“Yunie”). Sphere Grid White/Black Magic headers and the Status screen learned counts match their lists.
     Esc › Mods shows each version on the name line.
     Result:

385. **Magus Sisters deaths** (B428 magus-sisters-deaths, a1b990232). Remastered, Remiem temple: beat the Magus
     Sisters (and any fight where enemies die together). Each body keeps showing until the game itself dissolves it,
     and the pyreflies rise at that moment: once per death, never a burst twice when a monster is revived and falls
     again. Belgemine's farewell (Remiem, lmyt01) has more pyreflies.
     Result:

386. **Frame Telemetry panel** (B433 frame-telemetry, 0b895880a). Shift+F9 (or the Debug Launcher `~` › frame-telemetry)
     opens a panel with a per-frame bar chart of where time goes, the game's own 30 Hz thread below it, and a verdict
     line (game ticks/s against 30 at ×1, missed deadlines, display fps, main-thread work). Try Baaj (heavy effects):
     the game thread runs about 20 updates/s there, which is the "×1 feels slow" you reported. Export CSV writes a
     file in the data folder. The panel hides while the bug report or Esc menu is open. Bug reports gain a
     "Game thread" section.
     Result:

387. **KO'd bodies lie on the floor and stay in view** (B425 ko-body, d238e01f6). Remastered, Calm Lands
     (Catoblepas) or any fight: let a party member be KO'd. Rikku (and everyone) lies flat on the ground with knees
     that bend, never frozen in the air or propped up by ribbons, sashes or coat tails. If the body falls outside the
     battle's idle shot or under the menus, the camera eases back a little (within limits) to keep it in view, and
     eases back again after a revive. Options › Game "Keep KO'd fighters in view" (or `--ko-framing=off`) turns
     it off.
     Result:

388. **Smarter Autobattle replaces F4 auto battle** (B432 smart-autobattle, 525a650eb). Any battle with Rikku,
     Wakka and Auron: press F4. A draggable "Smarter Autobattle" window opens top right with Pause/Step, the
     profile and the rules (toggle with 1-9 or a click). Rikku Mugs once she has Mug, Wakka hits flyers first, Auron
     armoured fiends first. Turn every rule off (or pick the `plain` profile) and the picks match the game's own auto
     battle. F4 off mid-battle hands the turn straight back to you. Esc › Mods › Smarter Autobattle shows battle
     stats and suggestions; logs go to the data folder's `mod-data/smart-autobattle/logs/`. Check whether the Next
     row says why a rule was skipped (e.g. "[skipped: rikku_mug: no Mug command]"); the review pictures didn't show it.
     Result:

389. **Small UI fixes 3** (B435 small-ui-fixes-3, c7353f496). (1) Esc › Mods: every Mods page ends in a
     Back · Resume bar that stays put while the list scrolls; keys, pad, pointer and mouse button 4 all reach it, and
     the legend reads "[↓] Back · Resume". (2) Theater: Skip FMV is hidden and "X / B cancels" shows instead.
     (3) Triangle › Equipment: gear-card abilities sit in two fixed rows at every UI scale, long French names
     included. (4) Aeons: the Magus Sisters card shows all three sisters. (5) Route maps and the airship NavMap: place
     names and the HELP line sit on the art, not 1.44× off.
     Result:

390. **Party picker models sharp, Tidus facing you** (B426 menu-models-sharp, 7763d7782). Triangle › Party: the seven
     models are drawn at their on-screen size (no longer soft), Tidus faces the camera in the first and last slot, and
     long weapons stay inside the screen. With a long weapon on the first member at 16:9 that member is drawn about 80%
     of the others' size. Is that size trade-off fine, or should the blade cross the edge instead? Also check the
     focus turn toward the camera (now slower).
     Result:

391. **Ability Curator: unlearn abilities** (B431 ability-unlearn, cheat mod, off by default). Enable it in
     Esc › Mods (cheats on). Triangle › Abilities: Z (or Square, or the button) twice unlearns the selected ability;
     moving between presses cancels. Starting abilities, Kimahri's starting Rages, fixed commands and the last one in
     a tab are greyed with the reason. Esc › Mods › Ability Curator lists unlearned ones with Learn again (refused in
     battle). The Sphere Grid node stays activated. Unlearn one, save, load: does it stay unlearned?
     Result:

392. **Auto battle skips the results** (B411 auto-battle-results, 38534c4dc). With auto battle on (F4) and Settings ›
     Game › "Skip battle results in auto battle" on (default), the results screen runs through the AP/gil count and the
     spoils by itself. Win a battle with your equipment full: the results stop at the gil count and the exchange is
     yours to answer. With the row Off, the results wait for you as before.
     Result:

393. **No Primer Helper window on the airship map at 26/26** (B440 primer-navmap-complete, f9cac23fb). With all 26 primers
     known, the destination screen shows no Primer Helper window. Load a save with fewer: the folded window comes back.
     Result:

394. **Evrae summon and Load during a stuck battle** (B434 evrae-summon-stuck, 84068bea8). On the airship deck
     (Evrae), summon an aeon: it walks in and the battle goes on, at ×1 and at speed. In a battle that hangs, press
     Load: after about 1 s the loading screen says what it waits for, and after 3 s the battle ends and the load goes
     ahead. Try Cancel while "The battle is ending…" shows: you should not be left stuck. A long Overdrive or summon
     with Load pressed mid-animation should finish on its own first.
     Result:

395. **Window and taskbar icon** (B450 exe-icon, 352b50083). The icon is the final art (night sea, coloured light trails,
     FFXU lettering). In a build with it, look at the game's window title-bar icon, its taskbar entry, and the
     exe's icon in a file manager. All three should show the FFXU icon, not Unity's default. (The exe icon check is the Windows build; on Linux the
     window/taskbar icon comes from the player's UnityPlayer.png, which the build checks compare against the source
     art — your eyes on the window itself are the last word.)
     Result:

397. **Yuna's wedding dress** (B439 yuna-wedding-outfit, 4c224f315). Settings › Graphics › Character models › Yuna
     now offers FFX / FFX-2 / Wedding dress. Pick Wedding dress: Yuna wears it in the field, in battle and in the
     menus, in both looks (Classic uses the game's low-poly dress, which has no eyelids, so it doesn't blink). Check
     her scale, the staff grip and the long back panel while she runs. Without FFX-2 data only the FFX-2 button greys
     out; Wedding dress still works.
     Result: 2026-12-16 19:48 (build 216): "good that we have her wedding dress model in high poly in battle, looks a
     lot better"; HD for every outfit in battle asked → B482.

398. **Stolen items on the results screen** (B430 results-stolen, 43a3ac305). Steal from a fiend with Rikku, then
     win or flee: the results show a purple "Stolen" band with who stole what and how many, apart from the drops. Load
     a save from inside a battle: the next battle's results show no stale stolen rows. Known: after a flee with only a
     steal the page still shows an empty "AP earned" heading, and at UI 150% eight won items overflow their column.
     Result:

399. **CAPTURED over a captured fiend** (B412 capture-float, de7c73d64). Settings › Mods: turn on "capture-helper".
     Equip a Capture weapon and capture a fiend that is not at 10 yet: a teal ring closes in over the fiend, CAPTURED
     settles at its middle, holds, then rises away. A kill without a Capture weapon shows nothing. Settings › Mods ›
     Capture helper › "Captured effect" swaps the ring for a net.
     Result:

400. **Menus after F4 auto battle** (lead fix 31e6a2dbd, your 2026-12-16 report on 208). Fight a battle with F4 auto
     battle on, then back in the field open the Triangle menu, a shop or the Monster Arena: they show and take keys as
     before (in 208 they vanished until the game was held).
     Result:

401. **Hair follows the head with weight** (B442 hair-motion, 2da8c3753). Walk, turn and stop with Yuna, then FFX-2
     Rikku (her ponytail hangs from the crown and keeps its shape through a turn), at any frame rate: the hair swings
     the same on a stop at 30, 60 or 144 fps, with no trailing or jitter. Please also watch c107's HD
     braids in the Gagazet cutscenes (mtgz08, mtgz02): no developer save reaches them.
     Result:

402. **Seymour's death on Gagazet releases pyreflies** (B447 seymour-pyreflies, 056810630, your 2026-12-16 06:40
     request on 202). After the Seymour Flux fight, in the cutscene where he fades, Remastered sends three large
     pyrefly bursts off his body as it fades. Classic shows nothing new.
     Result:

403. **Back to ×1 is ×1; a cutscene skip taps through lines; heavy fights stay smooth** (B443 speed-fixes, 8fbdca981,
     your 2026-12-16 reports on 202/203).
     - In a cutscene at ×4 or ×8, set the speed back to ×1: it plays at ×1 (in 203 it dropped to about ×0.25).
     - Skip the Zanarkand Dome cutscene (dome04) with Skip: the skip now presses through open dialogue lines as your
       Confirm mashing did, and stops for real choices. No developer save reaches the voiced line you reported, so
       please try that one.
     - Run the Yunalesca fight at ×4 and ×8: animations move smoothly instead of in steps (the game clock still runs at
       the speed you picked).
     - In a cloister, pick ×8 by hand during a skip: it stays at ×8 afterwards.
     Result:

404. **Gear like gear you marked for sale is marked when you get it** (B449 auto-sale-marks, 8ca39ffe3, your 2026-12-16
     request).
     - Mark a piece for sale, then win, find or buy another just like it: it arrives marked, and the battle results
       gear list shows the sale glyph on it. Settings has the switch (on by default).
     - A piece you customize where it lies is not new gear and is never marked.
     - Changed by the review, veto if you prefer the old rule: unmark (or favourite) any one piece of a kind and that
       kind stops being auto-marked. Before, it only stopped once the last marked piece of the kind was unmarked.
     Result:

405. **The airship NavMap radar turns smoothly at its ×1 pace** (B451 navmap-radar-smooth, d5eb34eff, your 2026-12-16
     screenshot).
     - Open the airship destination screen at ×1, then at ×3: the radar sweep (bottom left) moves smoothly at your
       frame rate, at the same speed both times (before, it stepped at ~15 frames a second and ran 3× faster at ×3).
     - Please also look at it once in Classic (F7): the review could not run that view.
     Result:

406. **The free camera looks nearly straight up and down** (B458 free-cam-pitch, 185acee50, your 2026-12-16 request).
     - Switch to the free camera and look up with the mouse or right stick: it now goes to 89° up (before it stopped
       at 35°), and to 89° down. It should never flip over at the top.
     - First- and third-person cameras keep their old limits.

407. **CAPTURED says which capture it was** (B452 capture-count). Settings › Mods: turn on "capture-helper". Equip a
     Capture weapon and capture a fiend: the word over the fiend reads `CAPTURED 7/10`, the fiend kind's count after
     the capture over ten, and should sit well over the fiend with both effects (*Soft ring* and *Net*). Kill two of a
     kind with one hit: one word says 6/10 and the other 7/10. The capture that fills a kind says 10/10.
     Result:

408. **Mod action lists scroll one row at a time** (B446 mod-actions-scroll, 09ed8f75b). Esc → Mods → a mod with many
     actions (Save Editor › Ronso Rages): hold the pointer over the list and press Down several times. The cursor
     moves one row each press and never jumps back. The description and status lines under the list keep their
     height whatever they say, and their text is as easy to read as the rows.
     Result:

409. **Game texts show a key badge, not a grey box** (B403 game-text-key-icons, f404da311, your 2026-12-16 reports).
     Play with a keyboard, then an Xbox and a PlayStation pad, at Interface scale 100 % and 150 %. Wherever a game
     message, choice, tutorial or blitzball help names a button (the Via Purifico "C: Confirm direction" hint, the
     blitzball "Press C to select.", the tutorials, the warp list), the button is a small key badge in your device's
     label and the look's key colour, on the words' baseline, with no grey box and no square brackets. Battle and menu
     help lines still show `[X]` (B465).
     Result:

410. **Room map Field Tools: drag the player to a new spot** (B466 minimap-dev-menu, 8ef7205bd, your 2026-12-16
     request). Dev build, in the field: M opens the room map, then ~ (pad Y) slides in Field Tools. With the switch off,
     a drag orbits and the arrow can't be lifted. Turn on "Drag to teleport", drag the gold arrow (Shift/LB slows it),
     try open sea (red ring, no drop), Esc or right-click cancels, then drop on floor. ~ closes only the tools; close
     the map and walk on from the new spot. Also try Place player (arrows/stick, then Enter/A), Copy position and
     Copy room ID. Pad, clipboard and camera/follower feel after a drop are untested.
     Result:

411. **Via Purifico gate: open a one-way gate again with Room Flags** (B445 room-flags, 70388e270, your report). In
     Settings › Mods, turn on "Room Flags" and "Allow cheat mods". Load a save in the Via Purifico room where the gate
     closed behind you, open Esc › Mods › Room Flags, and on the row "Map group 8 · save+0x1f8 = 1 · one-way" press
     "Set 0 & reload". The room reloads and the gate is open again. Other rooms list their door, gate and lift flags
     the same way; story flags other rooms also use are not listed.
     Result:

412. **Esc menu shell: breadcrumb, Back/Close, clickable key badges** (B453 esc-menu-shell, 83f3397d0). Open the Esc
     menu. Top left shows where you are ("FFX|Unity" alone at the root page, "FFX|U › Settings › Display" further in); click a higher level to go back up. Top
     right has ← Back (hidden at the top page) and × Close. The bottom left shows your keys as badges; the ones that do
     something can be clicked. Esc, pad B/○, the mouse back button and Start each go back one level or close, on every
     page (Mods, a mod's actions, filter, logs, Settings, Saves, Rename). In Settings › Controls start rebinding a key,
     then click ← Back: the rebinding stops. On a 4:3 window "Go to" appears in the left column.
     Result:

413. **Grant AP & Spheres: Party Status window** (B422 grant-party-window, b0aa79d51, your request). In Settings › Mods
     turn on "Grant AP & Spheres" (and "Allow cheat mods"). Open Esc › Mods › Grant AP & Spheres and tick "Show party
     status window": a Party Status table (S.Lv, S.Lv total, AP now / next with a bar) opens. It stays readable over
     the Esc menu (no page text showing through), in the field and in battle. Drag it, close it with [×], tick the box
     again: it reopens where you left it. Grant some AP: the rows update, and the mod's page shows the whole result in
     its output box under the rows. Should the dragged spot be kept after you quit the game?
     Result:

414. **Yuna's sphere at the Mi'ihen agency plays as a scene** (B444 sphere-playback-control, e50bb3b54, your report).
     Watch the sphere: WASD and clicks do nothing, the game's camera frames the scene, the room map stays off, a bug
     report says cutscene, and walking in the field afterwards works. If you can, play it on a 120 Hz or faster
     display: that is the case the review fix covers.
     Result:

415. **Save Editor: items, key items and Al Bhed Primers** (B457 save-editor-4, 3cbff2ae5, your request). In Settings ›
     Mods turn on "Save Editor" and "Allow cheat mods". Esc › Mods › Save Editor › Items opens a window with three tabs.
     Items: set a count, add an item you don't hold, remove one. Key Items: Summoner's Soul and Aeon's Soul show the
     gold "game checks" mark; the first click is refused ("press again to confirm"), the second releases it; hold it
     again and the Aeons menu's Customize/Learn rows come back. Jecht's Sphere releases in one click. Primers: toggle
     one and watch the Primer Helper's count follow. Save, reload: the changes stay.
     Result:

416. **Jecht Spheres on the map** (B436 jecht-sphere-map, cae7305b3, your request). In Settings › Mods the bundled
     "Jecht Spheres" mod is on by default. In a room with a sphere you haven't taken (for example Moonflow - South
     Wharf), the minimap and the room map show a lavender sphere marker, held on the minimap's rim when it is off the
     edge; the label reads "Jecht Sphere n/9". Take the sphere: the marker dims (or hides, with Settings › Mods ›
     Collected spheres: Hidden). Turning the game's Markers setting off hides it, and fog hides it as it hides a chest.
     Result:

417. **Fold marks and the Airship Helper hiding at 9/9** (B460 small-ui-fixes-4, d9cd4801d, your reports). (1) In
     any battle, click the "Smarter Autobattle" window title to fold and unfold it: the words don't move, only the
     small chevron left of them turns from right to down. The same goes for section heads, ▸/▾ list rows and the
     Esc › Mods fold rows. (2) On the airship with all 9 destinations found, open the destination screen: the Airship
     Destinations window stays shut. (3) Esc › Mods › "Show / Hide Airship Helper window" still opens it by hand.
     (4) To turn the hiding off: Settings › Mods › the Airship Helper card › "Hide when all destinations are found".
     Result:

418. **Z cycles a mark back to empty** (B475 mark-cycle-fav, 9956aa140, your report from kino01). On the Equipment
     page, pick a piece of gear and press Z four times: no mark, then For sale, then Favourite, then no mark again (the
     favourite is cleared, not stuck). Set a favourite, save, reload: pressing Z still goes Favourite → none. A cleared
     favourite is no longer kept out of auto-sale or pinned in shops.
     Result:

419. **Kimahri's mane, outfit cloth at speed, weapon grips** (B438 costume-cloth, 9d93a245a). Remastered look.
     (1) Kimahri's mane and beard, close up: shaded, with no flat grey stripes, and no dark rim or halo against the
     walls or sky. F7 to Classic: as before. (2) The FFX-2 or wedding outfits in battle at ×1 and ×4: scarves,
     feathers and the skirt swing at game speed, stay on their own side of the legs and don't jump when the
     character turns; hands grip the weapon instead of lying flat. Heeled shoes may still sink or float a little
     (follow-up).
     Result: 2026-12-16 19:42 (build 216, omeg00_a battle): Yuna's heeled feet still off the ground → B481.

420. **Gagazet cave lights keep their pace at ×3** (B423 flicker-at-speed, a91061ef5). Gagazet cave (mtgz07) with
     "Flickering lights at normal speed" on: play at ×3 for a minute and switch between ×1 and ×3 a few times. The
     crystal lights keep their slow ~2 s glow and never turn into a fast flicker. The Besaid temple and the Classic
     braziers also keep their ×1 pace at ×3.
     Result:

421. **Airship map arrow whole over sea and land** (B459 airship-map-arrow, ba6d6abde). Board the airship and open the
     destination map in both looks (F7). Move the cursor through the rows: the red arrow should be whole wherever it
     sits, over sea or land. The same rule now also applies to models s022, w074, w075, w092 and m020 (Flame Flan):
     where they appear, they should look as before, without parts that vanish behind water or effects. Their
     real-time shadow does not change.
     Result:

422. **Key badges in plain help lines** (B465 plain-label-key-icons, cb629badb). Help lines show key badges, not `[X]`:
     the battle Trigger/Reels help ("Press ○ at the right time!") and the menu's "△: Display Status". Check both looks
     (F7) and a pad. The badge sits on the text line and follows the device, and a colon or full stop after it has a
     small gap (message windows too). Classic badges are square and Remastered badges are rounded. FFXU's own Esc menu
     key row should look as before.
     Result:

423. **Jecht Sphere count in every room** (B477 jecht-sphere-count, 6f94da04c). Load any save: the bottom-left title
     shows `Jecht Spheres: n/9` in every room; a click unfolds it; Settings › Mods › Jecht Spheres › Count window
     hides it. Esc › Mods shows the same count. Take a sphere: the toast `Jecht Sphere n/9` appears and the title
     counts up.
     Result:

424. **Music, Voice and Effects sliders act at once** (B470 audio-volumes, 8b03706a5). In the field (e.g. Besaid),
     open Esc › Settings and move Music to 0, then mute it: the music goes silent at once with the menu still open,
     and comes back when raised or unmuted. Do the same in a cutscene (e.g. Mi'ihen) and in a battle, and try Voice
     and Sound effects: each changes only its own sounds, at once.
     Result:
425. **Long target names fit their row** (B441 battle-small-4, b0ce424c9). In a battle with a long enemy name
     (Japanese: the longest your game shows), open the Target list at UI 100%, then 85% and 150%: the name is whole
     on one line (smaller than the other names if it must be), its HP is under it, its status chips are on the
     name's line and end inside the list, and no row changes shape by itself. Then KO a fighter beside the command
     menu: the camera steps back until the body lies clear of the menu without widening the view.
     Result:

426. **No bands entering Agency Front** (B479 kami04-texture-flashes, 58c8923f4). From the Thunder Plains, enter
     Agency Front (kami04) in both looks at ×1.5 and once at ×1: the first second inside shows no full-screen green or
     violet bands, only the usual mist and lightning. Do the same entering kami00-kami03. If you still see one bright
     frame on entering in Classic, say whether it is the whole room flashing bright before the fade-in (a known
     follow-up) or coloured bands (this bug).
     Result:

427. **Wedding dress stays outside her legs** (B469 wedding-dress-cloth, 9594532c8). Load a save with Yuna leading
     in the wedding dress (Esc › outfit). Run in circles and stop sharply at ×1, ×2 and ×4: her heel never comes
     through the back panel, and both waist sprays settle back within about a second of each stop. In battle (idle,
     attack, victory pose) the dress stays outside her legs. Her hair sways gently when she turns, like her usual
     outfit. In a busy room with several cloth characters (Luca or Kilika) the frame rate matches the dress off.
     Result:

428. **Yuna and Rikku in high detail in battle** (B482 battle-outfit-models, dc5479319). Remastered, a battle with
     Yuna and Rikku (any outfit: FFX, FFX-2, wedding). Both are the high-detail models. Yuna's two hands sit on the
     staff with no gap; when she casts or uses an item her off hand eases off instead of snapping. FFX-2 Rikku has
     her claw on her forearm and keeps her shield. Let Rikku be KO'd: she falls as a ragdoll, claw still on. F7 to
     Classic: the game's own battle models, FFX-2 swaps still holding their weapons. Known: a little green sleeve
     shows through under the shield on her left forearm (follow-up).
     Result:

429. **Battle menu grids have normal row heights** (B486 battle-grid-rows, 889795d23). In a battle at a narrow window
     (about 631×1343) at UI 75 %, then at a normal window: open Special, Skill and Item and the main command list.
     Rows are normal height and the highlight stays inside the panel. Pick a target: long names show whole.
     Result:

430. **Mods name their author** (B487 mod-authors, e05f51d68, your 2026-12-17 request). Settings › Mods: the bundled
     mods show "by FFXU" after the version, small and muted. In a test mod folder, `author = "XertroV"` in `mod.toml`
     shows "by XertroV"; `authors = ["Alice", "Bob"]` shows "by Alice, Bob"; no author shows nothing; a very long
     name is cut and ends in "…", and the on/off box stays on the card. Lua mods can read `ffxu.authors` (API 40).
     Result:

431. **One cursor sound per move** (B476 menu-cursor-sound, c94bb6fc7). Open a long list in the game's menus (a shop,
     a PC-menu page, the sphere grid, the gil panel) and make one move that passes several rows: click a row far down,
     click Max when Yojimbo asks for gil, or click a far sphere-grid node and confirm. Before: the cursor sound played
     once per row passed. Now: once per move; the confirm sound after it is still there. Your own key or pad taps each
     sound once, also right after such a move. No other menu sound changed.
     Result:

432. **Menu figures sized feet to head** (B480 picker-feet-to-head, 36bfda482). Wear the wedding dress (Settings ›
     Yuna outfit) and open Triangle › Status, Abilities and Equipment, and the party picker. Before: wedding Yuna was
     shrunk (the dress counted as height). Now: she is as tall as the others with her feet on the card line, and the
     hem stops at the card. Lulu is slightly taller than before. Long weapons (Tidus, Auron) still stay in their cell.

433. **CAPTURED stays over the battle's last fiend** (B478 captured-last-fiend, 0ca95e9dd). Settings › Mods: turn on
     "capture-helper". Equip a Capture weapon and capture the only fiend of a battle (Garuda in `kino01_a`), at ×1 and
     at ×4: `CAPTURED n/10` shows over the fiend and stays about two seconds, over the results once the battle has
     ended; the battle's end does not take it off, whichever fiend of a longer battle was captured last. A capture
     in the middle of a battle reads as before (owner checks 399 and 407). Known: the word draws under the results'
     panels, so once the panel is fully up it is faint behind the glass (×4, two fiends); say if it should sit on top.
     Result:

434. **Heels and boots stand on their soles** (B481 heeled-feet, e2c79d173). Put Yuna in her wedding dress, then in an
     FFX-2 outfit. Look at her feet up close in battle (Omega Ruins if you can) and in the field, standing, then
     walking and running. Before: the heel lay flat with the toe lifted in the air. Now: the heel stands on the heel
     with the toe on the floor; boots sit flat on their soles. Tidus's, Rikku's (FFX and FFX-2) and the others' feet
     look exactly as before.
     Result:

435. **Walk as another character** (B483 walk-model-mod, 830f4f634). Esc › Mods › Walking model: pick Yuna, Auron
     or Rikku, or Yuna's wedding dress. Walk in Besaid in Classic, Remastered and Remastered HD: feet on the ground,
     Rikku's strips hang. Change rooms: the choice stays. Talk to someone and let a cutscene start: at the first camera
     cut Tidus comes back with no blank frame, and your pick returns when you have control. In battle, blitzball and
     mini-games (Jecht Shot, chocobo races, lightning dodge) you see Tidus. Turn the mod off: Tidus comes back at once.
     Result:

436. **Bridges cast their deck shadow; indoor rooms unchanged** (B474 bridge-shadow, 219bc8ff6). Remastered, shadows
     on. Cross the Highroad/Oldroad bridge (mihn05): the path under it now shows a full deck shadow with plank gaps,
     not just the struts. Indoor rooms (Bevelle, Djose temple, the Zanarkand dome corridor) look as before, with no
     new dark bands from ceiling beams. Town squares with awnings (Luca) and caves (Cavern of the Stolen Fayth) gain
     at most small shadows under overhangs. Classic is unchanged.
     Result:

437. **The Esc menu's map preview is never a white box** (B471 pause-map-white, 22432c85d). During a cutscene, open
     the Esc menu, go to Settings (or any sub-page), file two bug reports from there, then Back to Home: the room map
     is drawn where it was, no white box. Do the same once after minimising and restoring the window while the menu is
     open, and once on the field in any room with a map. Close and reopen the menu: the map is still there. File a bug
     report from Home: the map in its screenshot is the one the page shows. Watch a movie and open the Aeons page: the
     pictures draw as before, with no flash of an empty picture. If a map ever fails to come back, its frame is empty
     after about 6 s, never white.
     Result:

438. **Notes on saves; Capture Helper "Captures here" window** (B473 mods-requests-2, 464cce83e). Esc › Saves,
     highlight a save, Note: type a line and press Enter. It shows under the name in the list and in the details, and
     that save is never cleaned up. Clear the box and press Enter to remove it; the save then rotates again unless
     pinned. Settings › Mods › Capture helper: turn the mod on, then *Region window* on. In a region with arena fiends a
     small **Captures here** window lists each fiend with `n/10` (dimmed at 10). Drag it where you like; it leaves in
     towns and at the arena and comes back in the next region. Its [×] turns *Region window* off: the window stays away
     until you turn the setting on again.
     Result:

440. **No grey leftover damage number under an enemy bar** (B472 gray-damage-ghost, 5ae9cb443). With boss bars on,
     fight the Bevelle Warrior Monks again at ×3, with a 9,999 hit or a kill in the fight before. No grey "-9,999"
     or other number under a monster nobody has hit, neither when a battle begins nor after a kill when the next
     monster stands in that place; a blow's own number still rises under the right bar and is gone by the next battle.
     With Capture Helper on, a capture word still plays over the results and goes when the next battle begins.
     Result:

441. **Jecht Spheres 1.2.0: ten spheres, a checklist, the count window off** (B485 jecht-sphere-ten, 51cfa2c39).
     Settings > Mods > Jecht Spheres: no count window bottom left in the field. The card has *Collected spheres*,
     *Count window* (Off) and a *Jecht Spheres* list with `n / 10` beside its label and ten lines in story order
     (Besaid, S.S. Liki, Luca, Mi'ihen Highroad, Mushroom Rock Road, Moonflow, Thunder Plains, Macalania Woods -
     South, Macalania Woods - Spring, Mt. Gagazet): a filled box for a sphere the save holds, a dimmed empty one for
     the rest. Collect a sphere, close and reopen Settings > Mods: `n / 10` and that box must have moved. Turn *Count
     window* On: the small window `Jecht Spheres: n/10` shows bottom left; its [x] closes it and *Count window* reads
     Off again (saved). Esc > Mods > `Jecht Spheres: n/10 found` opens the same checklist; a second confirm closes it.
     On the title screen the list says there is nothing to count yet. Had the window on under 1.1.0? Turn it on once
     more. Host-wide: mod settings files now keep only what you set; any mod setting you changed must still be as you
     left it.
     Result:

442. **Underwater KO bodies drift, KO eyes shut, overlay follows the camera** (B462 underwater-fixes, f80fede8f).
     Underwater battle with a KO (Wakka's trial, or any battle in the sea): the KO'd body sways and turns with the
     seaweed and drifts back to its spot; a big hit pushes it a moment later, like a wave. Its eyes close over
     about a third of a second and stay shut, also through Esc, and open on revive. Switch to the Free camera and
     back to Game: the underwater tint stays on the drawn view with no one-frame jump. F7 Classic: the eyes are
     the game's own again. On land a KO'd body lies still, as before. Close-ups of Tidus and Wakka with eyes shut
     were never taken, so look at their faces especially.
     Result:

443. **Save Editor: party and aeon attributes** (B484 save-editor-2, 993a072ad). Allow cheat mods. Esc › Mods › Save
     Editor › Party & Aeons: Attributes. Pick Tidus. Strength +1: only Strength moves, HP and its maximum stay. HP −1
     and +1. Max HP +100. Abilities: click a learned one to forget it, click again to learn it. Save in game, then
     load that save: every edit is as you left it (Strength one higher, the maximum 100 higher), in the window and on
     Triangle › Status. Try HP 0, or a max HP above 9,999 without Break HP Limit: a short toast says why and nothing
     changes.
     Result:

444. **Boss bars: aeon gauges, solid glass, fitted names, steady anchors, the FINAL FORM glow** (B429 boss-bars-aeons,
     5e4a41936).
     - dome06 Yunalesca: the FINAL FORM behind her is a soft glow you can barely read, and its glow is not cut off at
       an edge.
     - Magus Sisters during the summon, their attacks and Delta Attack: the sisters' OD gauges stay under their bars,
       and the glass behind bars and plates shows the scene blurred with no bright discs or dark holes.
     - omeg00 (Black Element) and any fiend with a long name: no "..." on its plate; the name squeezes instead.
     - A floating fiend (Dark Flan, Black Element) at ×1 and ×4: its bar no longer slides with the swing.
     - A boss that dies: its OD gauge goes with it while the band holds its place; a replacement monster in the same
       slot shows no gauge until the game shows its own.
     Result:

445. **Next-page mark, Stolen card, chest gear exchange, one-height results, settings chips** (B461 ui-polish-5,
     76f094720).
     - A multi-page message (Calm Lands arena, nagi07): the small next-page triangle is as crisp as the text, has
       its outline, and fades in and out gently instead of blinking. It still sits a little right of where the
       last line ends (an older anchor, a follow-up).
     - Battle results with a steal: "Stolen" is a card beside Items and Equipment in the panel's own colours,
       each item with its thief under it; with many steals the card shows what fits and counts the rest.
     - Open a chest with a full inventory right after a battle with a steal: the screen reads "Gear exchange"
       and lists none of the last battle's steals.
     - The results panel comes on screen at one size and never grows or shrinks afterwards. In the exchange,
       moving the pointer down "Equipment held" changes only the text under the list; scrolling the list top to
       bottom keeps one height; nothing slides or grows after the held list appears. The exchange panel is a
       little taller than before (about 47 px at 1600×900), and the held column shows about 0.15 s later.
     - Esc › Settings › Graphics, Classic look, at your window size: the chips beside Pyreflies and Path detail
       sit on the same line as the name, like Foliage and Vines.
     Result:

446. **Sin's clouds no longer flash at speed** (B405 sin-clouds-flash, 918871823; the fix itself is B479, first in
     build 221).
     - sins02 (the airship deck with Sin's clouds) at ×4, then ×1: the clouds drift and fade with no bright,
       straight-edged square popping in for a frame or two.
     - Look at the clouds' colour beside your build-195 video: here they render dark red/maroon, in your video they
       were bright tan. Say which is right in your build (a look-parity follow-up).
     Result:

447. **Next-page mark fades in from when it appears** (B492 message-mark-nits, 0c26a8102).
     - A multi-page message (Calm Lands arena, nagi07): each time the small next-page triangle appears it starts
       faint and fades in, never popping in mid-pulse; turning a page under a mark that stays keeps its pulse
       going without a blink.
     Result:

448. **FINAL FORM glow fades out on every side** (B491 boss-bars-nits, d260d0539). With boss bars on, fight a boss
     with a final form (Yunalesca's third form, or any boss whose bar shows the large "FINAL FORM" word behind it):
     the red glow around the word fades out evenly on all four sides, with no straight edge cutting it off at the
     top, bottom or ends.
     Result:

### 449. B495 brand-crumb: the menus' name is FFX|Unity / FFX|U
Build: the first build with B495. Press Esc: the menu's top left reads **FFX|Unity**. Open Settings (or Saves, Special
features): the path reads **FFX|U › Settings › …**. Clicking FFX|U goes back to the first page. Also look at the
first-run setup screen's title (FFX|Unity). Say if you want a different style (spacing, a thin bar, colours).

### 450. B498 subtitle-speaker-badge: "Subtitle speaker" defaults to Badge
Build: the first build with B498. Talk to someone: the speaker's name on subtitles is a **Badge**. Settings ›
Interface › Subtitle speaker reads Badge (your old saved Tinted, the old default, moved to Badge once; a style you
pick from now on stays).

### 451. B504 results-open-glass: the results panel's glass is there from its first frame
Build: the first build with B504. Win a battle (Remastered, then Classic): the results panel's glass and background
are whole from the first frame while the rows grow in; only the text fades in. Then skip the results fast (or use
auto battle at x4): the panel fades out smoothly, with no one-frame darker flash.

### 452. B513 face-shadow-stripes: no diagonal stripes on faces in Remastered
Build: the first build with B513. Remastered, ambient occlusion on (the default). Replay the cutscene you reported
(close-ups of faces) and look at cheeks and foreheads: the fine diagonal stripes that moved with the camera are gone.
Shading under hair, noses and at feet stays. The lane checked a similar scene (airship deck, Tidus close-up), not your
exact shot.

### 453. B502 aeon-ko-body: a KO'd member's body during a summon
Build: the first build with B502. In a battle, let a party member be KO'd (body on the floor), then summon an aeon:
the body fades out with the rest of the party (the game hides the party too) and lies there again when the aeon
leaves and the party is back. No body stuck mid-air or left standing. Tell us if you'd rather the body stayed visible
through the whole aeon fight (a design choice, not what the game does).
Result (the owner, 2026-12-17): keep the body on the field through the aeon fight and let it react (Yuna's
summon run kicks it, the aeon's landing and big attacks push it). Superseded by B519 ko-body-stays.

### 454. B505 slider-control: every Settings slider is easier to use
Build: the first build with B505. Settings › Audio (and Interface, Subtitle size): click anywhere on a slider's track
and the value jumps there, then drag; the knob is bigger and easier to grab, the bar is half its height with the
filled part in the accent colour. Click the value number (or Ctrl+click the slider) to type a value: Enter applies it
(clamped and snapped), Esc cancels. Interface scale still changes only when you let go or press Enter. Space and C
type into the field, not apply it.

### 455. B517 soundtrack-toggle: switch Arranged / Original soundtrack from Settings
Build: the first build with B517. Settings › Audio has a new row "Soundtrack: Arranged / Original" (the game's own
config setting; it belongs to the save). Switch it in the field and mid-battle: the playing track stops and restarts on
the other bank, as the game's own config menu does. Step it several times quickly: it settles on your last choice. On
the title screen, opening, loading screens and movies the row is greyed with the reason.

### 456. B508 sphere-autofill: Auto-fill on the Sphere Grid
Build: the first build with B508. On the Sphere Grid, press Auto-fill (or G): a preview shows the route, the nodes it
will light, the spheres and S.Lv it spends; confirm to run it. Specials (Master, Clear, Return, Friend, Teleport, Warp,
empty-node fills) are never spent. Please try (a) a character who holds at least as many keys of a level as there are
locks of that level left: the lock opens and the route goes on (or the run stops cleanly right after the key, one
notice); (b) Stop and Esc in the middle of a run: it backs out to Browse with one notice, what is done stays done;
(c) Pause and Resume. Owner 12-18: the Stop notice says "Stopped" (fixed in B529 autofill-sweep-legs, land
5750cf211: Stop and Esc both toast "Stopped", the driver notice reads "Stopped by player input"). B529 also makes the
route take every side gain Move & Sweep would: after a run, press Auto-fill again and nothing reachable beside the
walked route should still be dark; with only a few S.Lv it walks to its cluster and lights it.

### 457. B516 magic-urn-helper: which Magic Urn is right
Build: the first build with B516. A cheat mod, off by default: enable "Magic Urn helper" in Settings › Mods (with
"Allow cheat mods" on). In the Cavern of the Stolen Fayth Magic Urn fights, a gold RIGHT badge sits over the one urn
that is not the trap; hitting it uses it up (the badge clears, or moves to the next copy when the real urn was the
trap). Nothing shows in other battles (Evrae included). Please try a few urn fights and tell us if the badge was ever
over the wrong urn, or if a Wrong! came from an urn that had the badge.

### 458. B497 free-cam-keys: F toggles the free camera, P pauses
Build: the first build with B497. In the field, press F: the free camera turns on and the game holds (as the
operations menu's Free does); press P to let the game run and P again to hold it (a toast with the P key shows while
held); F again goes back to the game's camera. In a battle (Settings › Battle camera controls on), F turns the
battle's free camera on without pausing the battle: mouse and WASD/QE move it, a toast shows the F key while the
controls are on, F again gives the menus back. Tell us if anything reached the game that shouldn't have (cursor moving
in a menu while you flew the camera).

### 459. B494 watermark-font-prewarm: no hitch when FINAL FORM first shows
Build: the first build with B494. With boss bars on, fight a boss to its final form: the FINAL FORM watermark should
appear without a stutter (the first frames used to take 18-33 ms; now about 7-14 ms).

### 460. B518 save-editor-5: blitzball players in the Save Editor
Build: the first build with B518. With cheats on, open Save Editor › **Blitzball: Players & Techs** on a save of yours.
Pick a team and a player; raise the level (the slot count follows 3/7/12/20/30), learn a tech and equip it; save,
reload and check it all stayed. Click a card right after picking another player or slot tab: the edit goes to the
player and slot the card was showing. During a blitzball game every edit is refused with a toast.

### 461. B404 macalania-flora: Macalania's own flora
Build: the first build with B404, Remastered. In Macalania Woods (mcfr00 at your usual view, mcfr03) the vines are
replaced by crystal leaves, sprays, flowers, shards and motes cut from the room's own crystal textures, with a soft
glow, plus thin crystal strands. Look for pieces that blend into the room's crystal and blue light, with no black
specks at their edges. Kilika (klyt01) looks as before. Baaj underwater and Moonflow are not done yet.

### 462. B507 x2-yuna: FFX-2 Yuna's crown, skirt and hair tail
Build: the first build with B507. Walk Yuna in any room with the FFX-2 (Gunner) model on. Her crown is smooth with no
lump; her skirt and rope stay outside her legs when walking, seen from the side and from behind; standing still, the
hair tail hangs centred and never jumps to the other shoulder. Also walk Auron and Lulu with the walk-model mod:
Auron's coat tail should not flick; Lulu's belts may still poke a little on Tidus's walk (known follow-up).

### 463. B514 walk-model-yuna: Yuna (or anyone) as the walking model moves like herself
Build: the first build with B514. Pick Yuna (also try Auron or Lulu) as the walking model and walk in a 3D room and a
rebuilt 2D room. She uses her own walk, run and turn moves (Rikku turns with the leader's turns); her hair moves;
skirts and belts trail back a little when running and settle when she stops; in 2D rooms her legs no longer show
through the painted floor. Feet stay on the floor and characters on upper or lower levels are still drawn. Hair
moves only on models that have hair. With the FFX-2 model on, watch her skirt while running too.

### 464. B509 shop-lists: shop key badges, paging to both ends, faster Sell Marked
Build: the first build with B509. In a shop's Sell list the hint shows [Enter] confirm, [Z] Sell Marked and [Esc]
back as key badges. In a long list (shop, Equipment, the Items gear list) Page Up and Page Down go all the way: at
the top the window shows rows 1-8, at the bottom the last full page. Mark many rows and Sell Marked: it no longer
slows down when the walk has to scroll (about half a second a row). Press Page Down twice quickly: the second press
extends the walk and nothing jumps in the game's own window.

### 465. B515 sphere-grid-stats: what the Sphere Grid can still give
Build: the first build with B515. Open the Sphere Grid and press T (or the Stats button). Expand HP and Strength;
switch character with S/D and the summary follows; activate a node and the counts and "+N left" move. Wheel over the
panel scrolls the panel (the grid does not zoom); wheel over the grid still zooms. At 720p, scrolling reaches the
lock lines and the Sphere-made note, and the "(at most)" caveat is readable.

### 466. B520 free-cam-nits: nothing reaches the game in Free, P included
Build: the first build with B520. Field: press F (game holds, camera yours: WASD, mouse, Q/E). Press P: the game runs
on with the camera still yours and the toast says so; P again holds it; F gives the game's camera back. Nothing
pressed in Free should reach the game. Battle (Battle camera controls on, Battle free camera on): F gives you the
camera while the battle waits for a command; F again gives the menus back; P holds/runs the battle; after the battle
nothing stays held. Settings › Controls: rebind Free camera to G and check the toast, the operations menu help line
and the Battle free camera row say G; binding a Gameplay action to P is refused.

### 467. B488 underwater-ragdoll-cost: underwater KO bodies cost less; a settled body sleeps and is drawn swaying
Build: the first build with B488. Underwater battle with a KO (any battle in the sea): the KO'd body still sways and
turns in the current, as in check 442, and still moves when a fiend walks into it or a big hit lands. New to look at:
about four seconds after the body comes to float, its limbs keep the pose they had at that moment while the hips go on
swaying and turning; the hips' root turns alone and stops where its joints hold it (before, each limb settled a little
of its own). There should be no jump at that moment and none when it is shoved. `--ragdoll-sway=sim` gives the old
simulated sway, to compare. On land nothing changes.

### 468. B499 save-editor-3: the Save Editor's gear page (weapons, armour, auto-abilities)
Build: the first build with B499. Esc › Mods › Save Editor › Equipment & Auto-Abilities: pick an equipped weapon with
free ability slots and open an empty slot. An ability the piece already has shows as "Slot N", greyed, and pressing it
says "already on the piece". Pick another ability, save in game and reload that save: the ability is still there and
the wearer's stats look right. Clear slot 1 on a piece with two abilities: the list still names the second; the
slot-count tabs refuse a count below that slot. Close each Save Editor window once: it closes on the first press.

### 469. B522 urn-helper-2: the Magic Urn helper keeps the right urn after the first pick
Build: the first build with B522. Settings › Mods: turn on "Allow cheat mods", then Magic Urn helper (1.1.0). In the
Cavern of the Stolen Fayth urn fight a gold RIGHT badge sits over the urn to hit next and a light-blue TARGET badge
over the urn under your cursor. Hit the badged urn: RIGHT moves to the next un-hit urn (the real urn first, then the
lowest copy) and goes once only the trap is left. Leave the fight: nothing stays. In any other fight (Evrae's too) and
on the field there is no badge from this mod. Switching the mod on mid-fight shows both badges at once.

### 470. B531 flora-near-shrink: flora keeps its size as the camera comes close
Build: the first build with B531. Lake Macalania Agency Front (maca00), Remastered, Free camera: dolly toward the
crystal rock and ridge as in your five reports. The crystals keep their size and stay solid all the way in; only a
crystal right at the lens (within about 2 m) speckles away instead of filling the screen. Grass and bushes elsewhere
(Besaid, Kilika) behave the same: no shrinking as you walk up to them. The lake ice looks whole in Remastered and in
Classic (F7). Nothing blocks paths, doors or walking.

### 471. B526 small-ui-fixes-6: lightning window under the minimap, slider wheel, Stolen name, desert cactuar
Build: the first build with B526. Win a battle with a steal and nothing else won: the Stolen card is wide and the
name reads in full in both looks (e.g. "Sleeping Powder"). In the Sanubia desert rooms (bika*) the autosave mark is
a small green cactuar with a pink flower instead of the chocobo, in the same corner. In a cutscene with the lightning
strike window up, the minimap stays hidden and comes back after. The mouse wheel over a Settings slider no longer
moves it (arrows and pad still do).

### 472. B511 menu-model-fixes: one scale for the party chooser; Auron's arms; wedding Yuna's feathers
Build: the first build with B511. Open the party chooser (triangle): everybody is drawn on one scale, feet on one
line; Wakka and Rikku stand shorter than Auron and Kimahri. Yuna is drawn about 16 % smaller than in build 236,
because the tallest member sets the frame for all; if you would rather keep her at build 236's size (Kimahri then
16 % bigger), say so: it is a one-line change. Auron shows one sleeve and one bare arm in the chooser, as in the
room, in both looks. With the wedding dress on Yuna (`--yuna-outfit=wedding` or a save that has it) she is whole,
the feather fringes hang down both sides of the front slit, and through a whole idle turn they swing as in the
field without a jump once per turn. In a battle, a reserve member's hair and cloth in the portrait move as smoothly
as on the field.

### 473. B506 arena-helper: an Arena window and a region counter in the field
Build: the first build with B506. Settings › Mods › Arena Helper: turn on the Arena window and the Region counter.
The window does the arena keeper's job (Regions, Species and Creations tabs, each fiend with its capture count); drag
and resize it, it stays on screen in the field. The counter names the room's region and its captures (e.g.
"Mi'ihen Highroad 0/8"). Walk Macalania Woods mcfr01 → mcfr04 and the lake agency: the region shows Macalania in
mcfr01, mcfr02 and mcfr04, hides in mcfr03 (no random encounters there) and in the agency, and hides at the Monster
Arena itself. If you had Capture Helper's old "Region window" on, it moves to the Arena window once on first start.

### 474. B400 completionist: a Completionist checklist and the airship's "what's left" card
Build: the first build with B400. Esc › Mods › Completionist: the checklist groups (Aeons, Airship, Primers,
Celestial weapons, Dark Aeons, Jecht Spheres, Arena) with their counts and notes; scroll with the mouse wheel and the
right stick. On the airship destination screen, the card lists what is left at each place. Aeons should read 8/8 on
a save with every aeon. Tell us any row that is wrong for your save.

### 475. B527 sin-water-load-flash: Sin's water shows from the first frame after a load
Build: the first build with B527. In Remastered, load a save in sins00 (on Sin): the water shows from the first
visible frame, with no flat or missing water first. Also try a room change into and out of sins00, mtgz03 and
znkd12, a battle return there, and F7.

### 476. B528 battle-free-cam: F and a Free button for the free camera in battle
Build: the first build with B528. In a battle with Controls on, press F, or click Free on the camera bar: the free
camera turns on and off. Confirming a command does not toggle it. With Controls off the refusal names the setting. A
rebind of the key updates the bar's label. The bar sits clear of the turn-order tags.
`--battle-free-camera=off` names itself in the message.

### 477. B533 fiend-plate-entry: fiend name plates start at the fiend
Build: the first build with B533. In the Macalania battle (Snow Wolf, Ice Flan, Mafdet) with Boss Bars on, each plate
sits just above its fiend from the first frame, with no slide in from elsewhere. Also try a flying fiend (Evil Eye)
and an ordinary battle.

### 478. B510 voice-line-missing: Cid's line plays once, under his own subtitle, at ×2 and ×4
Build: the first build with B510. On the airship bridge (hiku08) at ×2, then ×4: Cid's "Hey, how you plan on getting
inside?" is voiced exactly once, under his own subtitle, and Lulu's "Well? Let's go!" doesn't play under it. Lulu's line
may be subtitle-only at those speeds (the window still closes early; that cause is a follow-up). At ×1 everything
sounds as before.

### 479. B519 ko-body-stays: a KO'd member's body stays down until revived, through an aeon's summon and dismissal
Build: the first build with B519. In a battle, let a member be KO'd, summon an aeon, dismiss it, then revive: the body
stays where it fell the whole time and gets up only at the revive. Also try Change while the aeon is out. Known gap:
pressing F7 back to Remastered while the aeon is out brings no body back (follow-up).

### 480. B535 capture-region-rooms: the Arena window shows the region you're in, in every room with encounters
Build: the first build with B535. Open the Arena window and walk Macalania Woods mcfr01 → mcfr02 → mcfr04: in each room
the region heading and all 10 fiends show without clicking, and a room with no encounters picks nothing. At the default
window size only about 3 capture cards show; scroll or make the window taller.

### 481. B536 exchange-stolen-autosale: no Stolen card in the gear exchange; auto battle skips it when every won piece is for sale
Build: the first build with B536. (1) Win a battle with steals while your equipment is full (Sanubia Desert, bika03): in
the gear exchange only "Equipment held" and "Equipment won" stand; the Stolen card fades out like gil and items. (2) With
auto battle results on and every won piece marked for sale (or auto-mark on and remembered), the exchange is skipped,
nothing is swapped, held gear is unchanged, and one log line names the pieces left behind. A piece not marked keeps the
exchange open as before.

### 482. B512 battle-entry-effect: the swirl, the white and the fade-in when a story battle starts
Build: the first build with B512. Start a story battle (for example one where the party is placed for you) in both
looks, at ×1 and again at ×2: streaks swirl from the middle of the screen out to the edges, the whole screen goes white,
then the battle fades in through thin streaks. No white panel inset with a live border (the old artefact). At ×2 the
white lasts the same number of game updates, so half as long on the clock.

### 483. B501 map-fog-walls: the map's fog of war stands as walls only at the edge of what you have seen
Build: the first build with B501. Open the map in Omega Ruins (omeg00/omeg01) and in a walked multi-level room (Sin's
sins02), in both looks, and tilt to the steepest view: the corridor you walked is clear with a dark band under YOU, no
flat fog slab over it; fog walls stand only where revealed ground meets unrevealed; unrevealed areas look like cloudy
fog, not a solid sheet. Known: in omeg01 Classic at the steepest tilt a 6-pixel sliver can leak.

### 484. B525 walk-model-keep: the walking model stays through chests, platforms, room changes and the Thunder Plains
Build: the first build with B525. Pick Auron or Yuna as the walking model. In Sin (sins04) open a chest, ride a moving
platform, then change rooms: the custom model stays through all three. On the Thunder Plains walk and dodge lightning:
the custom model stays. Then watch a story scene: it still shows the game's own leader, not your chosen model. Known:
sins04's chest and platform beats were checked by code only (no developer save there).

### 485. B464 autobattle-editor: Smarter Autobattle profile manager, rule editor and flow chart
Build: the first build with B464. In a battle (Macalania, F4 on) pause the mod with its button or **T** (P is now the
free camera's pause): the turn waits; **Resume** keeps the mod and its panel, and **Step 1 Turn** lets one turn
through. Esc › Mods › Profiles: the manager, rule editor and flow chart open over the Esc menu, stepped 40 px apart,
title bars on screen. Profiles: create, copy, export, import, delete (second press). With a long profile the editor's
rule list is its own scrolling box (wheel, scrollbar, right stick) and the buttons below it stay whole; in battle the
editor draws over the party panel. Known: the mod's own panel still sits under the party panel, so a long quick-rule
list runs under it at 720p; the editor opens over the left part of that panel at 720p (drag it); no node-graph editor
yet.

### 486. B524 auto-run-until: Smarter Autobattle runs in circles in the field until a goal is met
Build: the first build with B524. Bikanel desert (or any field room with encounters), F4 on: a small draggable
**Auto-run Until** window shows. Pick **None (run forever)** or **Captured all in this region**, press **Start**: the
lead runs loops on open ground and fights each battle with auto battle, then carries on. Open a menu, walk off with
your own keys/stick, change room or turn F4 off: it stops and the window says why. Talk to someone or hit a scripted
scene: it never steers through it ("Stopped: cutscene"); a short loss of control shows "Paused…" and resumes.
Known: the item-count stop is a later ticket; battle pause/resume and Captured-all were proven in tests, not yet live.

### 487. B463a airship-world-map: a 3D board of Spira for the airship's destination list (tech half, greybox)
Build: the first build with B463a. Start the player with `--airship-map-board` (add it to the end of the line in
`ffx.sh`). On the airship bridge open the destination list: a 3D board of Spira shows labelled places you have found.
Pick one with mouse, keys or pad: the game's own "travel here?" question comes up for that place and you answer it
yourself. Esc (or back) at any time, even while it is moving the cursor, gives the game's own list back. Known: the
look is greybox (B463b is designing it); password places sit at stand-in spots; "Besaid - Ancient Road #2" draws just
off the coast; the board is behind the flag until the design lands.

### 488. B542 auron-menu-arm: Auron's free arm hangs out of his coat in the menus
Build: the first build with B542. In the party chooser (Sphere Grid › Choose a member and the other triangle-menu
pages) and in the battle reserve portraits, Auron's free arm hangs out of his coat sleeve with a relaxed hand, in both
Remastered and Classic: no empty sleeve, no stiff hand across his chest. Walking in the field, the arm is still tucked
in the coat, as in the game.

### 489. B540 ui-fixes-7: slider handles on the track; Grid Stats clear of the footer
Build: the first build with B540. In Settings › Audio and Interface, every slider handle sits centred on its track,
the fill ends at the handle, and all eight move the same way (drag, click the track, keys, pad, wheel). In the Sphere
Grid with Grid Stats open (T), the stats panel never covers the node-info footer, at 4:3 and wide, in both looks.

### 490. B547 small-leftovers: "(no name)" in the exchange log, mod windows keep their place through a battle, Free carried into battle
Build: the first build with B547. Win a battle whose gear-exchange results leave behind a piece with no name: the
close log names it "(no name)" and never ends in an empty suffix. With an `under_minimap` mod window moved under the
minimap, fight a battle and come back into the same room: the window is where it was; walk or load into another
room: it starts at the top left until that room's minimap places it. Press the free-camera key (F) in the field and
walk into a battle: the battle camera bar shows "Camera · free" with Free lit, and picking Auto gives the camera
back; F pressed in battle shows the same, and F7 (look switch) changes neither.

### 491. B538 mod-window-collapse: a collapsed mod window folds to its title bar
Build: the first build with B538. Open the Monster Arena window and click the chevron: only the title bar stays
(about 41 px at 720p); click again and the full height comes back. Drag the folded bar by its title: it moves and stays
folded. Drag the grip at the bar's bottom-right corner: the window unfolds to the height it had and resizes from there.
Close it with [x] and turn it on again: still folded, same place and size. The same for every other mod window with a
chevron. A restart of the game does not keep the fold (nor the place and size), as before.

### 492. B539 map-fog-angles: the room map's fog of war reads right from every angle
Build: the first build with B539. In Omega Ruins (or any room with unexplored parts), open the room map (M) and orbit it
from the top down to a low angle. Unexplored parts stay as dim teal relief under a soft ground mist at every angle (no
box lid or cell walls); explored ground keeps its texture and colour, and a mint band on the ground marks where explored
ends. In Remastered the edge of the explored part is rounded, not a 40-unit staircase; Classic keeps crisp cells. Far or
deep parts the map fades stay faded, not brighter than explored ones. Walk a few steps into new ground and watch the
reveal: a cell mid-fade shows the mint band for about half a second. Say if that flash is unwanted.

### 493. B523 smart-autobattle-2: the Smarter Autobattle panel and its default profile
Build: the first build with B523. In battle, open the Smarter Autobattle panel: long rule labels wrap inside their list,
and long button labels wrap in every mod window. Drag the panel onto the party panel: it is moved clear where you drop it,
in both looks; at 720 px it scrolls in the room above the party panel. Fight a Malboro, Demonolith or Qactuar with the
default profile: Provoke, Silence Buster and Hastega are used until the fiend has the status and not again, and the
Provoke swap does not repeat each turn. With Auto-revive on, a KO'd Zombie is left alone and other KO'd members get a
Phoenix Down (Life only when no Phoenix Down is usable). Question: did "Phoenix Down first, Life only at 1 MP" mean
something else (for example, Life only when it is the cheaper choice)? It is a one-line change.

### 494. B534 walk-model-physics-2: hair, sleeves, skirt and tail on the walking model
Build: the first build with B534. Macalania (mcfr02), walking model on, Yuna then Kimahri, at x0.5 and x1: hair stays
calm (no strands thrown or reset), sleeves hang along the arms and swing with them, the skirt stays outside the legs, and
Kimahri's tail moves with him. Watch the first second of each walk and the stop: the skirt must not jump up and the
sleeves must not stick out (at x0.5 the review saw the jump in 2 of 20 first runs; say if you see it).

### 495. B554 completionist-regions: region cards say what is left
Build: the first build with B554. On the airship's destination screen, put the cursor on Calm Lands: the card's third
line wraps onto a second line ("· Monster Arena: Every Arena" / "Creation beaten") and nothing is cut, at any window
size. Sin shows "Nothing left in this region."; Bevelle's to-dos are under Highbridge. In Korean, Esc › Mods › Checklist ›
Celestial Weapons shows the game's own Korean weapon names, with no "{c:a}" in them.

### 496. B541 walk-model-save-sphere: the walking model stays through a save sphere and other events
Build: the first build with B541. Pick a walking model and touch a save sphere: the walker stays drawn through the sphere
window and the save screen. Talks, chests, shops and signposts keep the walker too; a real story scene hands back to the
game's model. Worth trying the Omega Ruins save sphere (the dev saves could not reach it), and a story scene that starts
with no camera cut or fade: that one still keeps the walker (a known gap, in BACKLOG).

### 497. B546 save-in-cutscene: save during an in-engine cutscene
Build: the first build with B546. During an in-engine cutscene (a character walking into a room, for example) press F6,
or use Esc › Saves › Quick save, or F12 Save now. The toast reads "Quick saved: Q-n · The save resumes at the room's
entrance." Load that save: the question reads "Load Q-n? Leaves this cutscene; progress since your last save is lost.
The save resumes at the room's entrance." on two lines (not a narrow column), and the room comes back at its entrance
with the scene playing again from the start, with the same party and story. A save made during a movie still behaves
as before (title-screen treatment).

### 498. B551 hd-tidus-shirt-back: every cloth-carrying body bone has a collider
Build: the first build with B551. In bjyt12 (Ruins, Fayth), Remastered look, high-detail models on, camera Free or
Third: walk in a loop with Tidus's back to the camera, at x1 and at x2. The original report was the shirt clipping into
his back mid-walk: watch the hood, collar and hem against his back, most of all when he turns. In any room with the
full party, no cloth (Lulu's skirt, Auron's coat back, Yuna's sash) should sit further off the body than before. At x2
the hood may still crease now and then; that is a known follow-up and happens with the new boxes off too.

### 499. B555 cactuar-autosave: a running cactuar for the desert's autosave
Build: the first build with B555. In the Sanubia desert (any bika room), change rooms so an autosave fires: the corner
indicator is a small green chibi cactuar running with right-angled arms and legs, not the chocobo. It fades in with no
hitch on the room change and fades out after about 3 s. Leave the desert: the next autosave shows the chocobo again.
Check both looks (F7). B555 shipped the Sprint design; you picked Sprint and asked for it cuter, so B560 (check 509)
replaced it with the Button look.

### 500. B553 auto-run-after-battle: Auto-run Until goes on after a won battle
Build: the first build with B553. F4 on in a field with random battles, open the Auto-run Until window and press
Start. Before the first Start the State line reads plain "Stopped". Win a battle: with "Skip battle results in auto
battle" on, the circle picks up again after the results; with it off, the line reads "Paused…" while the page is up and
the run goes on after Confirm. Esc, F4 off or a room change ends it, and the toast names the mod and the reason (for
example "Smarter Autobattle: auto-run: menu"). Worth trying: a lost battle, an escape, and a chest's gear exchange
(none were run live).

### 501. B544 autobattle-editor-followups: one notice when a mod is stopped for its budget
Build: the first build with B544. When a mod takes too long and is stopped, one box appears top centre naming the mod
("... took too long and was stopped; see Mods › Logs"), with the whole sentence (no "…") and no extra row in the pickup
feed; it goes after about 6 s. Worth trying at 4:3, at UI 150% and in Classic (only the default look was seen live).
Smarter Autobattle with a long profile should feel the same as before (same choices, fewer pauses per turn).

### 502. B537 arena-region-counts: Arena Helper's regions show true progress and real names
Build: the first build with B537. Open Arena Helper › Regions at the default size and again at 380x820: the list
fills the panel under the tabs and scrolls inside it (no clipped last row). A region counts as done only when every
fiend in it is at 10/10: Macalania with fiends at 9 and 8 shows its true fraction and is not dimmed; fiends not yet
caught show as "N unknown". The last three regions read Mt. Gagazet, Inside Sin and Omega Dungeon (area 14 uses the
game's own grid wording, not "Omega Ruins"). Also glance at the Mix Tracker and Save Editor lists: their heights should
be unchanged.

### 503. B552 remiem-door-emblems: the lit emblems on the Remiem Temple door are whole
Build: the first build with B552. At the Remiem Temple door once the emblems are lit (the moment in your earlier
report), at your usual size (2574x1347) on OpenGL Core and in both looks: all three emblems (top, lower left, lower
right) are whole, with no ragged cut-out edges and no missing fragments, from the normal camera and up close. Also
glance at a few other field and battle effects (fires, ground glows, spell cards): nothing should show through a wall
or a character standing in front of it.

### 504. B548 macalania-lake: deep ice, wind and snow on Lake Macalania
Build: the first build with B548. On Lake Macalania (maca00, maca02-05) in Remastered at your usual size: the lake's
ice shows cracks you can see down into, near floor height and on level ice only (shore ice keeps its own look); snow
blows low across the ice in gusts with a light haze; the snow sparkles and has a soft cold sheen. The old crystal
pieces are gone from the lake rooms (the forest keeps its own). Classic should look as before. If you prefer the old
look, `--crystal-look=current` brings it back; say which you want.

### 505. B550 macalania-hero-meshes: an icicle fringe at maca05 and a frozen seep at maca03
Build: the first build with B550. In Remastered at your usual size: in maca05 an icicle fringe hangs under the rock
lip (glaze runs down into icicles, the ends break off raggedly); in maca03 a frozen seep runs down the wall. Both take
their colour from the room's own ice and sky. Classic should look as before. Say if either piece looks out of place,
too bright or too grey.

### 506. B558 lake-gpu-cuts: Lake Macalania looks the same, and draws with fewer state changes
Build: the first build with B558. On Lake Macalania (maca00, maca02-05) in Remastered at your usual size: the lake
should look as in check 504 (deep ice with cracks, low wind, snow sparkle). Far cracks may sit very slightly
differently; nothing else should change. Kilika's moss and the path rooms should look as before, and Classic should
look as before everywhere. Say if anything on the lake, moss or paths looks different. If you are in a battle on
lake ice or moss ground, say whether the target outline shows through the ground (not checked live yet).

### 507. B559 lake-polish: the subtle lake is the default, no ridges along the road, snowier snow
Build: the first build with B559. On Lake Macalania (maca00, maca02-05) in Remastered at your usual size, with no
command-line flag: the lake shows the "New, subtle" look you picked. Walk the road across the ice in maca00 and maca02:
the parallel ridges or ripples along the path should be gone. The snow should read as soft, bright powder with broad
drifts, a cool blue in the hollows and a small, rare sparkle, not grey noise or wet ice. Classic should look as before.
Record page: http://x-boss:10435/ffxu/lake-polish/index.html. Say if any lake room looks worse than before.

### 508. B561 hero-meshes-match: the Macalania ice pieces match the room's colour and texture
Build: the first build with B561. In Remastered at your usual size: in maca03 the frozen seep is now your option A,
three frozen ledges with candles; in maca05 the icicle fringe from round 2. Both should take the room's own colour,
painted texture and texel size, so they read as part of the wall and ice, not as a separate, more saturated blue.
Classic should look as before. Record page: http://x-boss:10435/ffxu/hero-meshes-match/. Say if either piece still
looks out of place, too teal or too grey.

### 509. B560 cactuar-cute: a cuter autosave cactuar (Button)
Build: the first build with B560. In the Sanubia desert (any bika room), change rooms so an autosave fires: the corner
cactuar is now the Button look, a round body with big low eyes (teal lens, two glints), blush, a small "o" mouth,
three yellow quills and chunky right-angled limbs, running towards you. It fades in and out as before (about 3 s) with
no hitch. Compare page with all four takes (Sprint, Button, Plush, Haniwa), clips and a live in-game clip:
http://x-boss:10435/ffxu/cactuar-cute/index.html. I picked Button (cutest at the real 64x51 px size; Plush washed
out on sand, Haniwa read stern, Sprint's eyes vanished). Say if you want another; it is a one-line switch.

### 510. B567 bugreport-gate-flake: a bug report's quick save is quiet
Build: the first build with B567. In play, file a bug report (Insert): only the report's own toast ("Report saved:
...") shows, no "Quick saved" toast and no picture beside it. The report's quick save is still in the save list with
its thumbnail. F6 quick saves still show their toast as before. Say if the report key now feels slower or a second
toast appears (a report filed from the Esc menu's Saves page may still show "Quick saved"; known, follow-up).

### 511. B564 autorun-item-stop: Auto-run Until stops at an item count
Build: the first build with B564. In the field press F4 and open the Auto-run Until window; pick the condition
"Item count". You get an item row (name ×held), a goal with − and +, a search line and a picker of every item (held
ones first). Pick an item, set a goal above what you hold and press Start: the run goes on and stops once loot
brings that item to the goal, with a toast naming the item and count. Clicking the goal down to what you hold stops
the run on that click. Known: typing over the window while a run is on ends the run ("player took over"); the click
that opens the picker may show a small hitch. Say if the run fails to stop, stops early, or the picker is hard to use.

### 512. B463b airship-map-design: the airship map in Glass or Minimal
Build: the first build with B463b. Board the airship and open its destination map (the game's 3D world map). The
game's list is replaced by FFXU's screen over the same map, Glass by default. Move the cursor (mouse, keys or pad):
the view turns to the place under it and holds while you hover; pick one and the game asks its own Yes/No. Press V
(or the pad's top button, or the chip top right) to switch to Minimal and back. The airship is tagged on the map;
places you flew to show as recents (keys 1-5 or a click). Settings › Interface › "Airship map" also offers The
game's (its own list). Gallery: http://x-boss:10435/ffxu/airship-map-3/index.html. Known: while the view turns, a
far place or the airship's tag can sit off screen. Say which look you prefer and if a pick lands on the wrong place.

### 513. B569 screen-keys-vs-mods: [T] Grid Stats with Smarter Autobattle on
Build: the first build with B569. With your usual mods on, open the Sphere Grid and press T: the Grid Stats panel
opens and closes, and both the panel title and the toolbar say "[T]". In a battle, Smarter Autobattle's panel now
says "Pause [Y]" and "Step 1 Turn [L]"; Y pauses and resumes. Known: a mod key you saved on T (or another FFXU
screen key) is now refused and left unbound, with a line in the log; Settings › Controls cannot rebind mod keys yet,
so edit that mod's settings.toml. Say if T still does nothing, or a mod key you used is gone.

### 514. B568 walk-model-auron: Auron's arm and Kimahri's tail on the walking model
Build: 269. With the walk-model mod on, Remastered, ×4, in Cavern of the Stolen Fayth (nagi05): pick Auron as the
walking model and stand still. His idle plays at its own slow pace (no racing arm), and his tucked hand stays inside
his coat, also right after a room load. Then pick Kimahri: his tail hangs and curls and swings as he walks. Known:
on the HD Auron model the tucked hand still hangs by the hip (the HD model has only the in-coat arm; B570 is on it).
Say if the arm still races, or a hand or tail looks wrong on anyone else.

### 515. B570 hd-auron-arm: HD Auron's tucked hand on the walking model
Build: the first build with B570. Remastered with HD field models on and the walk-model mod on: pick Auron as the
walking model and walk while the leader runs, turns, stops and plays scripted moves (e.g. nagi05 at ×1 and ×4). His
tucked hand should stay curled at the coat edge, never hang open by the hip. Known: menu figures (party picker,
reserve portrait) may still show HD Auron's arm out of the coat (follow-up). Say if the hand hangs anywhere.

### 516. B574 release-package: run the Windows exe on a Windows PC
Files: `FFXUnity-0.1.0-windows-x64.exe`, `SHA256SUMS` and `README.txt` from the main tree's
`.scratch/release-package/0.1.0/` after the full post-review rebuild (`tools/package.sh 0.1.0`; copy them to the PC; Steam with FINAL FANTASY X/X-2 HD Remaster installed there).
1. `certutil -hashfile FFXUnity-0.1.0-windows-x64.exe SHA256` matches its line in `SHA256SUMS`.
2. Double-click the exe. SmartScreen may say "Windows protected your PC" (the file is not signed): More info, Run anyway.
   No console window should appear; a small "Unpacking FFX Unity" window shows for a few seconds, then the game starts.
3. The first-run screen finds the game in your Steam library (or lets you pick the folder). Start a new game or load a
   save, play a minute, quit from the menu.
4. Run the exe again: no unpacking window this time, it starts straight away.
5. Check `%LOCALAPPDATA%\FFXUnity\` holds one `0.1.0-win-...` folder, nothing was written beside the exe, and saves
   are in `%USERPROFILE%\AppData\LocalLow\ffx-unity\FFX Unity\documents\`.
6. (Optional) Delete `%LOCALAPPDATA%\FFXUnity\` and run again: it unpacks again and your saves are still there.
Say if any step differs, especially a missing DLL or "VCRUNTIME" error, a console window, or the game not found.
Known: wine only proved a headless boot; this is the first real Windows run.

### 517. B574 release-package: run the Linux file on the Steam Deck or a desktop
Files: `FFXUnity-0.1.0-linux-x64`, `SHA256SUMS` and `README.txt` from the same folder (copy them to the Deck, e.g.
into Downloads; Desktop Mode, with the game installed through Steam).
1. In Konsole: `sha256sum -c --ignore-missing SHA256SUMS` says OK for the file.
2. `chmod +x FFXUnity-0.1.0-linux-x64`, then double-click it in Dolphin (or run `./FFXUnity-0.1.0-linux-x64`). The
   first run unpacks for a few seconds (a progress window, or a progress line in the terminal), then the game starts.
3. The first-run screen finds the game in your Steam library. Load a save, play a minute, quit from the menu.
4. Run it again: it starts straight away. `~/.cache/ffxunity/` holds one `0.1.0-linux-...` folder; saves are in
   `~/.config/unity3d/ffx-unity/FFX Unity/documents/`.
5. (Optional, Deck) Add the file to Steam as a non-Steam game and start it from Game Mode.
Say if it fails to start (copy any terminal output), if a glibc or "version not found" error shows, or if the pad
does not work. Known: built against glibc 2.35 (SteamOS 3.5+ and Ubuntu 22.04+ are newer).

### 518. B572 airship-map-fixes: airship screen keys, route marks, off-screen course, Completionist
Build: the first build with B572. On the airship destination screen (Glass and Minimal): hold Down past the last row;
it wraps to the first and pauses a beat. Keyboard X, the pad's circle and the mouse back button go Back. Open the bug
report box there, on the Aeons page, in the Shop and in battle; type, press Enter, Esc and X, click inside the box:
nothing behind it moves. Pick a far place: the course stops at the screen edge with an arrow and the place's name; no
yellow ball trail and no red cone under Glass or Minimal ("The game's" shows them). With mods on, the Completionist
card lists Sin's and the Calm Lands' captures and sits clear of the Destination panel. Known: clicking a battler through
the box in battle can still pick it (older); at 4:3 with both ends off screen only the first stretch of a course draws.
Say if any key leaks through the box, or a card says "Nothing left" while captures remain.

### 519. B577 cloth-round: wedding train edge, feathers, KO scarf, braids
Build: the first build with B577. Macalania (maca01): walk Yuna in the wedding dress along the left edge; the train
edge stays whole, with no flicker and no dark patch (the review saw part of the train draw darker for two frames:
say if you see it). Bevelle: run in the feathered outfit; the feathers stay out of the swinging arms. Battle: let
Rikku get KO'd; her scarf lies on her body and settles, not standing up. Anywhere with Rikku: her braids hang and
swing from below the head. Lulu walking: her skirt cuts her shins no more than before.
Result:

### 520. B582 cutscene-speed-hang: voiced lines end with their voice above ×1
Build: the first build with B582. At ×2 and ×3 on devsave 6 (Besaid's arrival): every voiced line ends with its
voice, with no silent wait and no Confirm needed. A long unvoiced talk box (a Kilika villager) still takes one
Confirm per page. Say whether ×4 is too quick to read ("Yeah!" is up 0.15 s there).
Result:

### 521. B575 audit-small-fixes: hint rows on one line, Smarter Autobattle flees the Magic Urn
Build: the first build with B575. (1) Monster Arena (fiend list, then Back): the footer hint is one line, never two
letters a line. Equipment, Party Picker and the Sphere Grid footer: each hint row on one line at UI 0.85, 1 and 1.25.
(2) With Smarter Autobattle on and Magic Urn Helper off, a Magic Urn battle: the party flees (Flee, else a Smoke
Bomb) and gets out; with Magic Urn Helper on, the profile stands back. An older saved profile needs Restore
defaults to get the urn rules.
Result:

### 522. B581 endgame-pyreflies: more pyreflies for big deaths, no white wash in close-ups
Build: the first build with B581. (1) Braska's Final Aeon (and other big aeons and bosses): its death releases about
140 pyreflies (was about 12); Sin's fins and core, Oblitzerator, Evrae, Omnis and Gui release 170-200. Small fiends
are unchanged. (2) The Seymour/Maester close-up at Dream's End (sins06, your report 2026-12-20 17:14): pyreflies near
the camera stay thin and fade at the screen edge, and the frame is no longer washed white-grey. This scene was not
reproduced in a clip, so the wash fix is tested by rule only; please say if it still happens.
Result:

### 523. B576 battle-leftovers: the Magus Sisters come back to Yuna at Sanctuary Keeper
Build: the first build with B576. At Mount Gagazet's Sanctuary Keeper (mtgz08), summon the Magus Sisters, then
Dismiss them: Yuna walks back to her place (before, the Sisters stood far off and Yuna walked away). Try Fight and a
win with them too. Shiva at Remiem, both looks: the flicker you reported was not reproduced (only camera cuts and the
sash change between frames); say if the ice or a face still flickers, and when.
Result:

### 524. B579 sin-forced-paths: one-way arrows on the room maps
Build: the first build with B579. Inside Sin (sins02) the room map shows four small blue darts at the drops, and
Omega Ruins' first drop shows one; the legend says "One way". No other room has one. Walk to Omega Ruins' first drop
and confirm you cannot climb back across it, and say if a drop you know of has no dart.
Result:

### 525. B573 walk-model-minigames: the chosen walker stays through Sin and walk-ins
Build: the first build with B573. Choose Rikku (or HD Auron) as the walker: (1) walk sins09 into sins04 and through
the Sin challenge loop: the walker stays, no flicker to Tidus; (2) walk the exit 327 to 204: the new room shows the
walker from the start; (3) play the Jecht Shot on the boat: Tidus kicks, the walker is back when control returns, no
flip between attempts; (4) ride a chocobo in the Calm Lands: Tidus rides (riding as the walker is a later lane), the
walker walks before and after; (5) walk the chase of Sin and Home's escape: the walker stays while you walk.
Result:

### 526. B580 endgame-battle-ui: boss-bar diamonds, part-chip numbers, FINAL FORM, an Auto-Life option
Build: the first build with B580. (1) Yunalesca's bar (developer save 100), at each UI scale and at 4K: each gem has
its ring, the lit one its frame and the seat under them its rim; the gems' slanted edges are smooth. The rings are a
little thinner than before. One pixel of the seat's lower rim under each gem's bottom tip takes a purple tint: worth a
look. (2) The final battle (developer save 110): kill a Yu Pagoda; the number under its chip is the HP it had (5,000 on
an untouched one), the boss's own number is unchanged and nothing sits in the boss band; no grey ghost number.
(3) FINAL FORM behind the name reads a little crisper and is still soft. (4) Settings > Mods, "No eternal Auto-Life
(Yu Yevon)": off is the base game; on with Allow cheat mods on, a knocked-out member stays down against Yu Yevon; on
without it, one message per battle. (5) Yu Yevon's join effect after the pagodas: does the black screen with one glow
still show? (not reproduced here; a follow-up).
Result:

### 527. B549 macalania-forest: more of the game's own plants, light and living wood in the forest
Build: the first build with B549, Remastered. Walk Macalania Woods (mcfr00-04, mcfr12-14; developer save 54 starts in
mcfr00): up to 30 extra crystal plants of the room's own kinds at trunk bases, root joins and path edges, none on the
path and thinned close to the camera; the ground, roots and bark lit a little richer by the crystal light (not
brighter); the bark's own grain near the floor (never moss). Classic draws none of it. The lake and the mcyt rooms look
as before. Gallery: http://x-boss:10435/ffxu/macalania-forest/index.html. Look for a lit patch on the back of a root
or bark where the game draws nothing (the overlay is drawn on both faces; a follow-up).
Result:

### 528. B578 moonflow-flora: the Moonflow's own plants, calmer water plants
Build: the first build with B578, Remastered. Walk the Moonflow (genk rooms; developer save 47 starts in genk01): no
generic Remastered ferns or bushes; more of the room's own water lilies, blossoms and reeds on the still water and its
own tufts on the banks, nothing foreign. Water plants in any room with still water sway gently (stiffer, about a
third of the old amplitude). Classic draws none of it. Gallery: http://x-boss:10435/ffxu/moonflow-flora/index.html.
Look for a plant floating above open water or one hanging over a bank edge.
Result:

### 529. B586 airship-glass-mouse: wheel scrolls the destination list, hover names, cursor sound, more labels, HUD order
Build: the first build with B586, Remastered. On the Airship bridge, open the destination screen in Glass, then
Minimal: the mouse wheel scrolls the list (not the selection) and the row under the pointer lights up after a
scroll; hovering a row or a map mark highlights it and shows its name; each row change plays the game's cursor sound
once, never a burst on a fast wheel spin. More place names show, never overlapping each other, and crowded ones take
turns every few seconds. Plugin windows, toasts and the bug report draw over the list, and clicking them never clicks
through. Marks have a dark halo and ring. The globe spins at half speed while Glass/Minimal is open and lines up again
when you back out to the game's own airship menu.
Result:

### 530. B587 airship-game-menu-mouse: the game's airship top menu (List / Input / Search) takes the mouse
Build: the first build with B587, both looks. On the Airship bridge, open the game's own destination menu (List /
Input / Search): moving the mouse over a row moves the game's cursor there with one cursor sound per move; a left
click opens that row; a right click or the mouse's Back button backs out of the list, Input, Search, the yes/no ask
and the top menu. A "Right Click: Back" hint shows bottom left after mouse use and hides when the mouse rests. Leave
the pointer resting on a row, close the menu with the keys and reopen it: the cursor stays where the game puts it.
Plugin windows, toasts and the bug report over the menu take the mouse first. Same in Classic.
Result:

### 531. B584 sins06-auron-pyreflies: a few pyreflies stay beside Auron in the Dream's End close-up
Build: the first build with B584, Remastered. Play Dream's End (sins06) to the close-up of Auron: a few small, dim
pyreflies drift beside and behind him, and none cross his face. Press F7: Classic shows none, as the game does. Also
watch Auron's farewell in the ending (sins07). In Macalania or the Farplane, a cutscene close-up of anyone shows no
extra flies.
Result:

### 532. B585 wedding-train-floor: Yuna's wedding train lies on the deck, no flicker, still wings
Build: the first build with B585, Remastered. Load a developer or your own save with Yuna in her wedding dress on the
airship deck (hiku19) and walk and stand at x1 and x2: the train's tail lies on the plating and drags behind her,
with no flicker and no clipping into the deck; while she stands, the back feathers stay still. A small piece of
train past the console can look detached from some angles (older than this change, a follow-up).
Result:

### 534. B589 hd-rikku-ragdoll: HD Rikku's ribbons fall as cloth when she is KO'd; face and hair stay on her neck
Build: the first build with B589. A Calm Lands battle with Rikku on her HD model, Remastered, at x1 and x2: when she is
KO'd her two long blue ribbons fall and settle on the ground as fabric (not standing stiff in a V), and in a
free-camera close-up from the front and from behind her face, chin and hair stay on her neck. Then the same with HD
Lulu and HD Yuna, and with the FFX-2 outfits (Rikku and Yuna).
Result:

### 536. B594 wedding-train-fabric: Yuna's wedding train hangs and drags like fabric, not jelly
Build: the first build with B594, Remastered. With Yuna in the wedding dress on the airship (hiku05 corridor, hiku19
deck), walk, turn and stop at x1 and x2: the train's panels stay together as one cloth, trail a little behind her and
settle on the deck without springing back or pulsing. The back feathers stay still while she stands. After a slow
walk the train now takes about 2 s to come to rest (0.6 s before): tell us if that reads as syrupy rather than heavy
cloth. `--no-cloth-seams` gives the old drapes for a side-by-side.
Result:

### 535. B593 map-fog-strength: unexplored ground on the room map hides its layout
Build: the first build with B593, Remastered. Open the room map (M) in Omega Ruins (omeg00) or any room you have only
partly walked, top-down and tilted low: the unwalked part of the room is a faint dark haze close to the background,
with no corridor shapes, ledges or outline showing; the path you have walked and its mint edge stay bright. Tell us if
unexplored ground is now too hard to tell from "outside the room". Classic is unchanged.
Result:

### 533. B590 spoils-model-blank: results-screen weapon tiles show a loading arc, then the model (cause still open)
Build: the first build with B590, OpenGLCore if you can. Win a battle that drops weapons (Calm Lands, Rikku's
Devastator if it comes up): each 3D weapon tile shows a small turning arc until its model is drawn, then the model
fills the tile. If a tile is dark or shows a tiny turned model again, send a bug report from that screen: its log
lines starting `ffx spoils 3D:` say whether the model moved after it was framed or was drawn wrong.
Result:

## Done

439. **Moonflow wharf stall: keep the NPC in front of the painted counter, or hide him? (yes/no)** (B437 npc-over-2d,
     c73ffc2c0). Nothing changed: in genk06 (Moonflow south wharf) the NPC in yellow trousers stands in front of the
     stall's counter, as in the original game in this camera (the counter is painted into the far backdrop). Answer yes
     if Remastered should hide actors behind painted counters using invisible cut-outs from the room's other camera
     (outlines within about 5 px; would affect 20 rooms, most hiku00/hiku20/hiku05 and ikai01). No keeps the game's look.
     Result: no, keep the original look (the owner, 2026-12-17): option B (hiding actors behind painted
     counters in 20 rooms) is not wanted.

291. **Zanarkand cloister skip lands you at Spectral Keeper** (B321 zanarkand-cloister, 0c1f5f322). Enter the Zanarkand
     Cloister of Trials (`dome07`, from `dome01` at story 2767) and choose "Skip it" or "Skip it + Destruction Sphere":
     you land in `dome02` (story 2775) and fight Spectral Keeper (Magistral Rod granted with "+ Destruction Sphere"),
     not the Chamber of the Fayth. After the win the lift scene fades to black and the battle results appear: press
     Confirm until they close, and the scene goes on to the Chamber of the Fayth without the skip offered again.
     Result: works (the owner, 2026-12-14): the skip takes you to the Spectral Keeper fight.

35. **All six Cloisters of Trials can be skipped, Destruction Sphere included** (lane B38; landed c142782; in the first
    build after 040). Extends 28 to Kilika, Djose, Macalania, Bevelle and Zanarkand: entering any unfinished cloister
    offers the same panel, and "Skip it + Destruction Sphere" ends in the next room with that cloister's prize (Red
    Armlet, Magic Sphere, Luck Sphere, HP Sphere, Magistral Rod) and its statue counted for Baaj's six. Checked live on
    the test boxes in each cloister, all three choices. The panel no longer flashes over the title when a save loads
    straight into a cloister. With the game in English the "Prize taken" line names the item in English. A save of
    yours inside any of the five (or the B44 debug launcher's Cloisters tab when it lands) is the way to try it.
    Result: works (the owner, 2026-12-14): skipping with the Destruction Sphere in every cloister gets
    Anima at Baaj.

89. **Switch the progress builds to IL2CPP?** (lane B78 `il2cpp`; landed 45fafb49; build 065). A decision, not a
    try. FFXU can now build an IL2CPP player (C# compiled ahead of time) besides the usual Mono one. On the test box
    the same commit ran Classic Besaid at 357 fps with IL2CPP against 332 with Mono (main-thread work 2.55 against
    2.75 ms, p99 3.87 against 4.42 ms). Costs: the first IL2CPP build takes about 13 minutes (later ones about 33 s,
    Mono 52 s), the player is 251 MB instead of 171, and a 1.8 GB symbols folder is made beside it (never shipped).
    Lua mods passed their self-test under IL2CPP. Answer "switch" or "stay on Mono"; the steps to switch are in
    `docs/lanes/BACKLOG.md` (IL2CPP entry).
    Result: decided (the owner, 2026-12-06): builds made often (the hourly progress builds, lanes' players)
    use the fastest build, Mono; IL2CPP is for production/release builds. Progress builds stay Mono.
