ready 7ea954f74

# B559 lake-polish

**Default.** Subtle (.6, .55, .65) now ships with no flag (233c0abb9). `--flora-lake=subtle|classic|off` still works for A/B,
and `--flora-lake=new` brings back B548's 1,1,1. Classic is unchanged.

**Ridges: cause and fix (464d748b1).** B548's snow had two causes of the bands along the road:
- a sine sastrugi, `pow(.5+.5*sin(phase),3)`, at about 0.7 m spacing, which drew parallel ripples;
- a grain normal built from finite differences of LakeNoise, a value noise on a square lattice, which showed the
  grid as ridges at grazing light.

Both are now gone for every room that uses the lake shader (maca00, maca02-05). The drifts are now two rotated octaves of
value noise (3-12 m). They lie flatter on the walk floor (`LakeFloorPlace` onWalk), so the road reads smooth. A test
(7ea954f74, `TheSnowHasNoPeriodicRidges`) keeps any sine or lattice-gradient term out of the snow block.
Measured stripe strength across maca00's road: Classic 1.53, B548 subtle 2.12, polished 1.48.

**Snow.** A powder lift (brighter, less grey), a cool blue shade in the drift hollows instead of grey noise, and a finer,
rarer sparkle (grain .55, `step(.94)`, pow 40).

**Cost (x-left, --exclusive, GPU mean/p95/p99 ms; main mean):**

| room | before | after |
|---|---|---|
| maca00 GPU | 4.306/4.327/4.336 | 4.259/4.283/4.293 |
| maca00 main | 2.322 | 2.310 |
| maca02 GPU | 4.562/4.641/4.679 | 4.512/4.591/4.627 |
| maca02 main | 2.347 | 2.340 |

**Page.** http://x-boss:10435/ffxu/lake-polish/index.html is listed in galleries.html. Each shot (maca00 game and owner
cameras, maca02, maca04, plus maca03 and maca05) flips between Classic, B548 subtle and polished with buttons or the
1/2/3 keys. The page also has road crops at 1:1 and 2x, the cost and ridge notes, and an 8 s maca00 clip at 60 fps.

**Checks.** Sweep 7 15 27 on x-left: 3/3 PASS, all exact. `unity.sh check` OK (0 errors). EditMode filter 158/158 passed.
check-test-filter: OK.

**Decisions.**
- "Before" is release 258's player at `--flora-lake=subtle`.
- maca04 is map 54 (devsave 54).
- I kept B548's full strength as `new`.
- The page is a plain record flip page, not the choice-gallery template, because nothing is being asked.
- I added maca03 and maca05 to show the class fix holds in other lake rooms.
- The clip is 8 s from the owner's B548 camera.
- Ridges were measured as row-band energy over the road crop, not by eye alone.
